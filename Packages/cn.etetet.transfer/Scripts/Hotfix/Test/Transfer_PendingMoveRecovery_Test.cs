using System;
using ET.Server;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Test
{
    [FriendOf(typeof(DBComponent))]
    public class Transfer_PendingMoveRecovery_Test : ATestHandler
    {
        public override async ETTask<int> Handle(TestContext context)
        {
            await using TestFiberScope scope = await TestFiberScope.Create(context.Fiber, SceneType.TestEmpty,
                    nameof(Transfer_PendingMoveRecovery_Test));
            Scene scene = scope.TestFiber.Root;
            scene.AddComponent<TimerComponent>();
            scene.AddComponent<CoroutineLockComponent>();
            scene.AddComponent<DBManagerComponent>();
            scene.GetComponent<TestFiberDatabaseCleanupComponent>().RegisterLogicalDbName(LocationPersistenceConst.DBName);
            LocationComponent location = scene.AddComponent<LocationComponent>();
            location.LeaseOwner = Guid.NewGuid().ToString("N");
            location.IsPrimaryLocation = true;
            EntityRef<Scene> sceneRef = scene;
            EntityRef<LocationComponent> locationRef = location;
            var roles = GateSessionOwnership.Collection(scene);
            var db = scene.GetComponent<DBManagerComponent>().GetZoneDB(scene.Zone());
            EntityRef<DBComponent> dbRef = db;
            int zone = scene.Zone();
            BsonDocument hello = await db.database.RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1));
            if (!hello.Contains("setName") && hello.GetValue("msg", "").AsString != "isdbgrid")
            {
                Log.Console("Skipped Transfer_PendingMoveRecovery_Test: Mongo replica set required");
                return ErrorCode.ERR_Success;
            }
            db = dbRef;
            await LocationFenceStore.Initialize(db, zone);
            long id = IdGenerater.Instance.GenerateId();
            ActorId source = new(default, new FiberInstanceId(21, id));
            ActorId destination = new(default, new FiberInstanceId(22, id));
            location = locationRef;
            await location.Add(LocationType.Unit, id, source);
            var move = new BsonDocument
            {
                { "Id", 101L }, { "Source", source.ToString() }, { "SourceId", source.ToBsonDocument() },
                { "Staging", false }, { "Destination", "" }, { "Epoch", 1L }, { "SourceLease", 0L }
            };
            var record = new BsonDocument
            {
                { "_id", nameof(Transfer_PendingMoveRecovery_Test) }, { "RoleId", id }, { "Epoch", 1L },
                { "Active", true }, { "Until", new BsonDateTime(DateTime.UtcNow.AddHours(1)) }, { "Move", move },
                { "MapMembership", 81L }, { "PendingAdmission", new BsonDocument("Id", 101L) }
            };
            await roles.InsertOneAsync(record);
            Map2Location_ResolveMove resolve = Map2Location_ResolveMove.Create();
            resolve.RoleId = id;
            resolve.SessionEpoch = 1;
            resolve.MoveId = 101;
            resolve.CancelPrepared = true;
            resolve.ReconcileAbandoned = true;
            try
            {
                scene = sceneRef;
                await Map2Location_ResolveMoveHandler.Resolve(scene, resolve, Location2Map_ResolveMove.Create());
                return 8;
            }
            catch (RpcException ex) when (ex.Error == ErrorCode.ERR_LocationGetRetry)
            {
            }
            // A new Gate epoch invalidates the old transfer even with no player present on this worker.
            await roles.UpdateOneAsync(new BsonDocument("RoleId", id), new BsonDocument("$inc", new BsonDocument("Epoch", 1L)));
            var cancelled = Location2Map_ResolveMove.Create();
            scene = sceneRef;
            await Map2Location_ResolveMoveHandler.Resolve(scene, resolve, cancelled);
            if (cancelled.Committed || cancelled.Actor != source) return 1;
            var afterCancel = await roles.Find(new BsonDocument("RoleId", id)).FirstOrDefaultAsync();
            if (afterCancel["MapMembership"].AsInt64 != 81 || afterCancel.Contains("PendingAdmission")) return 9;
            location = locationRef;
            if (await location.Get(LocationType.Unit, id) != source) return 2;

            move["Id"] = 102L;
            move["Destination"] = destination.ToString();
            move["DestinationId"] = destination.ToBsonDocument();
            await roles.UpdateOneAsync(new BsonDocument("RoleId", id), new BsonDocument("$set", new BsonDocument("Move", move).Add("MapLease", 82L).Add("PendingAdmission", new BsonDocument("Id", 102L))));
            resolve.MoveId = 102;
            var completed = Location2Map_ResolveMove.Create();
            scene = sceneRef;
            await Map2Location_ResolveMoveHandler.Resolve(scene, resolve, completed);
            if (!completed.Committed || completed.Actor != destination) return 3;
            var afterCommit = await roles.Find(new BsonDocument("RoleId", id)).FirstOrDefaultAsync();
            if (afterCommit["MapMembership"].AsInt64 != 82 || afterCommit.Contains("PendingAdmission")) return 10;
            var replay = Location2Map_ResolveMove.Create();
            scene = sceneRef;
            await Map2Location_ResolveMoveHandler.Resolve(scene, resolve, replay);
            if (!replay.Committed || replay.Actor != destination || replay.MoveId != 102) return 4;
            location = locationRef;
            if (await location.Get(LocationType.Unit, id) != destination) return 5;

            location = locationRef;
            try
            {
                await location.CommitRoute(LocationType.Unit, id, destination, source,
                        (_, _) => throw new InvalidOperationException("injected ownership commit rejection"));
                return 6;
            }
            catch (InvalidOperationException e) when (e.Message == "injected ownership commit rejection")
            {
            }
            location = locationRef;
            if (await location.Get(LocationType.Unit, id) != destination) return 7;

            // Old disconnects must never clear the map writer of a live or newer Gate session.
            db = dbRef;
            long mapLease = IdGenerater.Instance.GenerateId();
            await db.database.GetCollection<BsonDocument>(nameof(MapInstanceLeaseComponent)).InsertOneAsync(
                    new BsonDocument("_id", mapLease).Add("Until", DateTime.UtcNow.AddHours(1)));
            var identity = new BsonDocument("RoleId", id);
            var binding = new BsonDocument("MapWriter", 17L).Add("MapLease", mapLease).Add("MapMembership", mapLease)
                    .Add("MapActor", destination.ToString()).Add("Epoch", 2L).Add("Until", DateTime.UtcNow.AddHours(1));
            await roles.UpdateOneAsync(identity, new BsonDocument("$set", binding));
            var close = Map2Location_CloseRole.Create();
            close.RoleId = id;
            close.UnitActor = destination;
            close.Writer = 17;
            close.SessionEpoch = 2;
            close.ExpiredSessionMapLease = mapLease;
            try { await Map2Location_CloseRoleHandler.Close(sceneRef, close); return 11; }
            catch (RpcException ex) when (ex.Error == ErrorCode.ERR_Cancel) { }

            await roles.UpdateOneAsync(identity, new BsonDocument("$set", new BsonDocument("Epoch", 3L).Add("Until", DateTime.UtcNow.AddHours(-1))));
            try { await Map2Location_CloseRoleHandler.Close(sceneRef, close); return 12; }
            catch (RpcException ex) when (ex.Error == ErrorCode.ERR_Cancel) { }
            close.SessionEpoch = 3;
            await Map2Location_CloseRoleHandler.Close(sceneRef, close);
            await Map2Location_CloseRoleHandler.Close(sceneRef, close);
            var closed = await roles.Find(identity).FirstOrDefaultAsync();
            location = locationRef;
            return closed["MapMembership"].ToInt64() == 0 && await location.Get(LocationType.Unit, id) == default
                    ? ErrorCode.ERR_Success : 13;
        }
    }
}
