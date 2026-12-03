using System;
using ET.Server;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Test
{
    [FriendOf(typeof(DBComponent))]
    public class MapManager_DrainHandoff_Test : ATestHandler
    {
        public override async ETTask<int> Handle(TestContext context)
        {
            await using TestFiberScope scope = await TestFiberScope.Create(context.Fiber, SceneType.TestEmpty, nameof(MapManager_DrainHandoff_Test));
            Scene scene = scope.TestFiber.Root;
            scene.AddComponent<TimerComponent>();
            scene.AddComponent<DBManagerComponent>();
            MapManagerComponent manager = scene.AddComponent<MapManagerComponent>();
            EntityRef<MapManagerComponent> managerRef = manager;
            EntityRef<Scene> sceneRef = scene;
            var database = scene.GetComponent<DBManagerComponent>().GetZoneDB(scene.Zone()).database;
            var hello = await database.RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1));
            if (!hello.Contains("setName") && hello.GetValue("msg", "").AsString != "isdbgrid")
            {
                Log.Console("Skipped MapManager_DrainHandoff_Test: Mongo replica set required");
                return ErrorCode.ERR_Success;
            }
            string primary = Guid.NewGuid().ToString("N");
            string standby = Guid.NewGuid().ToString("N");
            long epoch = await MapPlacementStore.AcquireOrRenew(sceneRef, primary);
            if (epoch == 0) return 1;
            manager = managerRef;
            manager.Boot = primary;
            manager.Epoch = epoch;
            manager.RemoteAllocation = manager.Ready = true;
            manager.Deadline = long.MaxValue;

            string map = nameof(MapManager_DrainHandoff_Test);
            MapInfo info = manager.AddChild<MapInfo, string>(map);
            EntityRef<MapInfo> infoRef = info;
            long allocation = OperationIdGenerator.NewId();
            MapCopy rejected = info.AddChildWithId<MapCopy, long>(1, 0L);
            rejected.CreationId = 201;
            rejected.HostBoot = rejected.HostName = "first";
            rejected.HostActor = new ActorId(new Address("127.0.0.1", 1), new FiberInstanceId(11));
            await MapPlacementStore.Reserve(sceneRef, map, rejected, allocation, 0, 0);
            await MapPlacementStore.MarkClosing(sceneRef, map, 1, 201);
            await MapPlacementStore.Forget(sceneRef, map, 1, 201);
            var unbound = await MapPlacementStore.Lookup(sceneRef, allocation, map, 0, 0);
            if (unbound.MapId != 0 || unbound.Token != 0 || unbound.Granted) return 2;

            info = infoRef;
            MapCopy replacement = info.AddChildWithId<MapCopy, long>(2, 0L);
            replacement.CreationId = 202;
            replacement.HostBoot = replacement.HostName = "second";
            replacement.HostActor = new ActorId(new Address("127.0.0.1", 2), new FiberInstanceId(12));
            await MapPlacementStore.Reserve(sceneRef, map, replacement, allocation, 0, 0);
            await MapInstanceLeaseHelper.Start(sceneRef);
            scene = sceneRef;
            long lease = scene.GetComponent<MapInstanceLeaseComponent>().LeaseId;
            if (!await MapPlacementStore.MarkReady(scene, map, 2, 202, 1002, lease, true, allocation, 0)) return 3;
            await MapPlacementStore.MarkClosing(sceneRef, map, 2, 202);
            await MapPlacementStore.Forget(sceneRef, map, 2, 202);
            var confirmed = await MapPlacementStore.Lookup(sceneRef, allocation, map, 0, 0);
            if (confirmed.MapId != 2 || confirmed.Token != 202 || !confirmed.Granted) return 4;

            if (!await MapPlacementStore.MaintainOrHandOff(sceneRef, primary, epoch, standby)) return 5;
            if (await MapPlacementStore.MaintainOrHandOff(sceneRef, primary, epoch, null)) return 6;
            var leader = await MapPlacementStore.CurrentLeader(sceneRef);
            if (leader.Boot != standby || leader.Epoch != epoch + 1) return 7;
            bool supported = MapHostAdmission.Supports(MapHostAdmission.ParseTypes("line,Normal"), CopyType.Line);
            if (!supported || MapHostAdmission.Supports(MapHostAdmission.ParseTypes("Line"), CopyType.Copy)) return 8;
            return ErrorCode.ERR_Success;
        }
    }
}
