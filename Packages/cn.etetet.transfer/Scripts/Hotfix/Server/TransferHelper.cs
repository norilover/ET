using System.Collections.Generic;
using System.Linq;
using MongoDB.Bson;

namespace ET.Server
{
    public static partial class TransferHelper
    {
        public static async ETTask TransferAtFrameFinish(Unit unit, string mapName, int mapId)
        {
            EntityRef<Unit> unitRef = unit;
            await unit.Fiber().WaitFrameFinish();
            unit = unitRef;
            await TransferHelper.TransferLock(unit, mapName, mapId, true);
        }

        // needLock 是否需要加上Mailbox协程锁
        public static async ETTask TransferLock(Unit unit, string mapName, long mapId, bool needLock)
        {
            if (needLock)
            {
                EntityRef<Unit> unitRef = unit;
                using var _ = await unit.Root().CoroutineLockComponent.Wait(CoroutineLockType.Mailbox, unit.Id);
                unit = unitRef;
                await TransferHelper.Transfer(unit, mapName, mapId);
            }
            else
            {
                await TransferHelper.Transfer(unit, mapName, mapId);
            }
        }

        private static async ETTask Transfer(Unit unit, string mapName, long mapId)
        {
            Scene root = unit.Root();
            EntityRef<Unit> unitRef = unit;
            long unitId = unit.Id;
            
            bool changeScene = TransferSceneHelper.IsChangeScene(unit.Fiber(), unit.Scene().Name, mapName);
            
            
            //1. 申请地图副本
            A2MapManager_GetMapRequest mapRequest = A2MapManager_GetMapRequest.Create();
            mapRequest.MapName = mapName;
            mapRequest.UnitId = unitId;
            mapRequest.MapId = mapId;
            ServiceDiscoveryProxy serviceDiscoveryProxy = root.GetComponent<ServiceDiscoveryProxy>();
            EntityRef<ServiceDiscoveryProxy> serviceDiscoveryProxyRef = serviceDiscoveryProxy;
            mapRequest.AllocationId = OperationIdGenerator.NewId();
            long allocationId = mapRequest.AllocationId;
            bool durable = unit.GetComponent<MapWriterComponent>() != null;
            var roles = durable ? GateSessionOwnership.Collection(root) : null;
            string previousMap = root.Name.GetSceneConfigName();
            long previousId = previousMap == "GateMap" ? 0 : root.Id;
            A2MapManager_GetMapResponse mapResponse;
            try
            {
                if (durable)
                {
                    allocationId = await DurableTransfer.Reserve(unit, allocationId, mapName, mapId);
                    mapRequest.AllocationId = allocationId;
                }
                serviceDiscoveryProxy = serviceDiscoveryProxyRef;
                mapResponse = (A2MapManager_GetMapResponse)await MapAllocatorRoute.Call(serviceDiscoveryProxy, mapRequest);
                unit = unitRef;
                if (durable)
                {
                    if (mapResponse.MapActorId != unit.Root().GetActorId())
                        await DurableTransfer.Run(unit, mapResponse.MapActorId, changeScene, allocationId);
                    else
                        await DurableTransfer.CancelReservation(roles, unitId, allocationId);
                }
                else
                {
                    await Transfer(unit, mapResponse.MapActorId, changeScene);
                }
            }
            catch (RpcException e) when (!MapAllocatorRoute.IsUnconfirmed(e.Error))
            {
                if (durable) await DurableTransfer.CancelReservation(roles, unitId, allocationId);
                throw;
            }
            //3. 通知副本，玩家已经传送进入副本
            A2MapManager_NotifyPlayerAlreadyEnterMapRequest a2MapManagerNotifyPlayerAlreadyEnterMapRequest = A2MapManager_NotifyPlayerAlreadyEnterMapRequest.Create();
            a2MapManagerNotifyPlayerAlreadyEnterMapRequest.MapName = mapResponse.MapName;
            a2MapManagerNotifyPlayerAlreadyEnterMapRequest.UnitId = unitId;
            a2MapManagerNotifyPlayerAlreadyEnterMapRequest.MapId = mapResponse.MapId;
            a2MapManagerNotifyPlayerAlreadyEnterMapRequest.PreMapCopyId = previousMap == mapResponse.MapName && previousId != mapResponse.MapId ? previousId : 0;
            
            serviceDiscoveryProxy = serviceDiscoveryProxyRef;
            if (durable)
                MapAllocatorRoute.NotifyCommittedMember(serviceDiscoveryProxy, a2MapManagerNotifyPlayerAlreadyEnterMapRequest).Coroutine();
            else
                await MapAllocatorRoute.Call(serviceDiscoveryProxy, a2MapManagerNotifyPlayerAlreadyEnterMapRequest);
        }

        private static async ETTask Transfer(Unit unit, ActorId mapActorId, bool changeScene)
        {

            EntityRef<Unit> unitRef = unit;
            long unitId = unit.Id;
            Log.Debug("start transfer1 unit: " + unitId + ", mapActorId: " + mapActorId + ", changeScene: " + changeScene);
            
            Scene root = unit.Root();
            EntityRef<Scene> rootRef = root;
            
            ActorId oldActorId = unit.GetActorId();
            //2. location加锁
            long locationLockToken = await root.GetComponent<LocationProxyComponent>()
                    .LockWithToken(LocationType.Unit, unitId, oldActorId);
            
            // 先从AOI中移除
            unit = unitRef;
            unit.RemoveComponent<AOIEntity>();

            ActorId newActorId = default;
            M2M_UnitTransferRequest request = M2M_UnitTransferRequest.Create();
            request.OldActorId = oldActorId;
            request.ChangeScene = changeScene;
            
            // 同一个进程
            root = rootRef;
            if (mapActorId.Address == root.GetSingleton<AddressSingleton>().InnerAddress)
            {
                foreach (Entity entity in unit.Components.Values.ToArray())
                {
                    if (entity is not ITransfer)
                    {
                        unit.RemoveComponent(entity.GetType());
                    }
                    else
                    {
                        // 清理掉不需要序列化的Entity
                        entity.ClearUnSerialized();
                        // 调用SerializeSystem
                        entity.BeginInit();
                    }
                }
                
                request.Unit = unit;
                
                // 这里需要移除Unit，但是不能Dispose，里面会把Unit部分数据Reset
                unit.GetParent<UnitComponent>().Remove(unit.Id, false);
            }
            else // 不同进程
            {
                //3. 拼装消息
                request.UnitBytes = unit.ToBson();
                foreach (Entity entity in unit.Components.Values)
                {
                    if (entity is ITransfer)
                    {
                        request.EntityBytes.Add(entity.ToBson());
                    }
                }
                unit.GetParent<UnitComponent>().Remove(unit.Id);
            }

            Log.Debug("start transfer2 unit: " + unitId + ", mapActorId: " + mapActorId + ", changeScene: " + changeScene);
            //4. 传送到副本
            root = rootRef;
            M2M_UnitTransferResponse response = await root.GetComponent<MessageSender>().Call(mapActorId, request) as M2M_UnitTransferResponse;
            newActorId = response.NewActorId;
            Log.Debug("start transfer3 unit: " + unitId + ", mapActorId: " + mapActorId + ", changeScene: " + changeScene);

            root = rootRef;
            //5. 解锁location，可以接收发给Unit的消息
            await root.GetComponent<LocationProxyComponent>()
                    .UnLock(LocationType.Unit, unitId, oldActorId, newActorId, locationLockToken);
            
            Log.Debug("start transfer4 unit: " + unitId + ", mapActorId: " + mapActorId + ", changeScene: " + changeScene);
        }
    }
}
