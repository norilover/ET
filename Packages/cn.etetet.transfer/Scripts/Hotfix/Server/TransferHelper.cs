using System;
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
            EntityRef<Scene> rootRef = root;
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
            string mapManagerName = serviceDiscoveryProxy.GetBySceneTypeAndZone(SceneType.MapManager, root.Zone())[0].SceneName;
            A2MapManager_GetMapResponse mapResponse = await serviceDiscoveryProxy.Call(mapManagerName, mapRequest) as A2MapManager_GetMapResponse;
            
            if (mapResponse.ReservationId == 0)
            {
                throw new InvalidOperationException("Map manager returned no reservation id.");
            }
            root = rootRef;
            string sourceMap = root.Name.GetSceneConfigName();
            long sourceCopyId = root.Id;
            bool cancelReservation = true;
            bool sourceRemoved = false;
            try
            {
                unit = unitRef;
                ActorId oldActorId = unit.GetActorId();
                root = rootRef;
                long token = await root.GetComponent<LocationProxyComponent>().LockWithToken(LocationType.Unit, unitId, oldActorId);
                try
                {
                    unit = unitRef;
                    await ItemJournalExecutor.FreezeForTransfer(unit);
                }
                catch
                {
                    root = rootRef;
                    await root.GetComponent<LocationProxyComponent>()
                            .UnLockWithRetry(LocationType.Unit, unitId, oldActorId, oldActorId, token);
                    throw;
                }

                unit = unitRef;
                M2M_UnitTransferRequest transfer;
                try
                {
                    transfer = DetachUnit(unit, mapResponse.MapActorId, oldActorId, changeScene);
                }
                catch
                {
                    // 构造消息时可能已移除部分运行时组件；在投递前终止这个残缺的登录实例。
                    unit = unitRef;
                    unit?.Dispose();
                    sourceRemoved = true;
                    root = rootRef;
                    await root.GetComponent<LocationProxyComponent>()
                            .UnLockWithRetry(LocationType.Unit, unitId, oldActorId, default, token);
                    throw;
                }

                // 从投递开始，网络超时或通用 RPC 错误都无法证明目标没有接管。
                cancelReservation = false;
                root = rootRef;
                M2M_UnitTransferResponse target;
                try
                {
                    target = (M2M_UnitTransferResponse)await root.GetComponent<MessageSender>().Call(mapResponse.MapActorId, transfer);
                }
                catch (RpcException e) when (e.Error == ErrorCode.ERR_TransferTargetRejected)
                {
                    cancelReservation = true;
                    sourceRemoved = true;
                    root = rootRef;
                    await root.GetComponent<LocationProxyComponent>()
                            .UnLockWithRetry(LocationType.Unit, unitId, oldActorId, default, token);
                    throw;
                }

                if (target.Error != ErrorCode.ERR_Success || target.NewActorId == default)
                {
                    throw new InvalidOperationException($"Transfer has no confirmed destination: {unitId}");
                }
                root = rootRef;
                await root.GetComponent<LocationProxyComponent>()
                        .UnLockWithRetry(LocationType.Unit, unitId, oldActorId, target.NewActorId, token);

                var entered = A2MapManager_NotifyPlayerAlreadyEnterMapRequest.Create();
                entered.UnitId = unitId;
                entered.MapName = mapResponse.MapName;
                entered.MapId = mapResponse.MapId;
                entered.ReservationId = mapResponse.ReservationId;
                serviceDiscoveryProxy = serviceDiscoveryProxyRef;
                await serviceDiscoveryProxy.Call(mapManagerName, entered);
            }
            finally
            {
                if (cancelReservation)
                {
                    var cancel = Map2MapManager_LogoutRequest.Create();
                    cancel.UnitId = unitId;
                    cancel.MapName = mapResponse.MapName;
                    cancel.MapId = mapResponse.MapId;
                    cancel.ReservationId = mapResponse.ReservationId;
                    serviceDiscoveryProxy = serviceDiscoveryProxyRef;
                    await serviceDiscoveryProxy.Call(mapManagerName, cancel);
                    if (sourceRemoved)
                    {
                        // 首次登录的 GateMap 不属于任何副本；管理器对不存在的源副本幂等返回。
                        var left = Map2MapManager_LogoutRequest.Create();
                        left.UnitId = unitId;
                        left.MapName = sourceMap;
                        left.MapId = sourceCopyId;
                        left.ReservationId = 0;
                        serviceDiscoveryProxy = serviceDiscoveryProxyRef;
                        await serviceDiscoveryProxy.Call(mapManagerName, left);
                    }
                }
            }
        }

        private static M2M_UnitTransferRequest DetachUnit(Unit unit, ActorId mapActorId, ActorId oldActorId, bool changeScene)
        {
            unit.RemoveComponent<AOIEntity>();

            Scene root = unit.Root();
            M2M_UnitTransferRequest request = M2M_UnitTransferRequest.Create();
            request.OldActorId = oldActorId;
            request.ChangeScene = changeScene;
            
            // 同一个进程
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

            return request;
        }
    }
}
