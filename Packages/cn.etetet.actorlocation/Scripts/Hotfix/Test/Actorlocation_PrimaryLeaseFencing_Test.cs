using ET.Server;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Test
{
    [FriendOf(typeof(DBComponent))]
    public class Actorlocation_PrimaryLeaseFencing_Test : ATestHandler
    {
        public override async ETTask<int> Handle(TestContext context)
        {
            await using TestFiberScope scope = await TestFiberScope.Create(context.Fiber, SceneType.TestEmpty,
                    nameof(Actorlocation_PrimaryLeaseFencing_Test));
            Scene scene = Actorlocation_TestHelper.PrepareLocationScene(scope.TestFiber);
            int zone = scene.Zone();
            DBComponent db = scene.GetComponent<DBManagerComponent>().GetZoneDB(zone);
            EntityRef<DBComponent> dbRef = db;
            var database = db.database;
            BsonDocument hello = await database.RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1));
            if (!hello.Contains("setName") && hello.GetValue("msg", "").AsString != "isdbgrid")
            {
                Log.Console("Skipped Actorlocation_PrimaryLeaseFencing_Test: Mongo replica set required");
                return ErrorCode.ERR_Success;
            }

            db = dbRef;
            await LocationFenceStore.Initialize(db, zone);
            db = dbRef;
            long key = IdGenerater.Instance.GenerateId();
            (long firstEpoch, _) = await LocationFenceStore.Read(db, "first", zone, key);
            db = dbRef;
            try
            {
                await LocationFenceStore.Read(db, "second", zone, key);
                return 1;
            }
            catch (RpcException e) when (e.Error == ErrorCode.ERR_LocationFollowerRejected)
            {
            }

            // Set database lease expiry directly instead of relying on scheduler timing.
            var leases = database.GetCollection<BsonDocument>(LocationPersistenceConst.LeaseCollection);
            await leases.UpdateOneAsync(new BsonDocument("_id", zone).Add("Owner", "first"),
                    new BsonDocument("$set", new BsonDocument("Until", new BsonDateTime(0L))));
            db = dbRef;
            (long secondEpoch, _) = await LocationFenceStore.Read(db, "second", zone, key);
            if (secondEpoch <= firstEpoch) return 2;

            var row = new BsonDocument("_id", key);
            db = dbRef;
            await LocationFenceStore.Write(db, "second", zone, secondEpoch, key, row);
            db = dbRef;
            try
            {
                await LocationFenceStore.Write(db, "first", zone, firstEpoch, key, null);
                return 3;
            }
            catch (RpcException e) when (e.Error == ErrorCode.ERR_LocationFollowerRejected)
            {
            }
            db = dbRef;
            try
            {
                await LocationFenceStore.Write(db, "first", zone, firstEpoch, key, row);
                return 4;
            }
            catch (RpcException e) when (e.Error == ErrorCode.ERR_LocationFollowerRejected)
            {
            }
            long count = await database.GetCollection<BsonDocument>(LocationPersistenceConst.RouteCollection)
                    .CountDocumentsAsync(new BsonDocument("_id", key));
            return count == 1 ? ErrorCode.ERR_Success : 5;
        }
    }
}
