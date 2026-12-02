using System;
using System.Collections.Generic;
using ET.Server;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Test
{
    public class DB_RoleJournalRecovery_Test: ATestHandler
    {
        public override async ETTask<int> Handle(TestContext context)
        {
            await using TestFiberScope scope = await TestFiberScope.Create(context.Fiber, SceneType.TestCase, nameof(DB_RoleJournalRecovery_Test));
            Fiber fiber = scope.TestFiber;
            var db = fiber.Root.AddComponent<DBManagerComponent>().GetZoneDB(fiber.Zone);
            fiber.Root.AddComponent<TestFiberDatabaseCleanupComponent>().RegisterLogicalDbName(nameof(DB_RoleJournalRecovery_Test));
            var store = new RoleJournalStore(db.database);
            long roleId = IdGenerater.Instance.GenerateId();
            var initial = new BsonDocument { { "gold", 500 }, { "item", 2 } };
            var owner = await store.Open(roleId, 1, initial);

            // Two distinct operations at one expected version: exactly one is accepted.
            var winners = new List<string>();
            var contenders = new List<ETTask>
            {
                Attempt(store, roleId, owner.Epoch, "buy-A", winners),
                Attempt(store, roleId, owner.Epoch, "buy-B", winners)
            };
            await ETTask.WaitAll(contenders);
            if (winners.Count != 1) return Fail(1, "two writers did not produce exactly one winner");
            string id = winners[0];
            var state = await store.Load(roleId);
            if (state.Version != 1 || state.LastOperationId != id || state.State["gold"].AsInt32 != 400 ||
                state.State["item"].AsInt32 != 5) return Fail(2, "journal replay lost part of the purchase");

            // Lost reply: original expected version, request id and intent must recover the same decision after compaction.
            await store.Compact(roleId, owner.Epoch);
            var filter = Builders<BsonDocument>.Filter.Eq("_id", roleId);
            var raw = await store.Collection.Find(filter).FirstOrDefaultAsync();
            if (raw["Tail"].AsBsonArray.Count != 0 || raw["SnapshotVersion"].AsInt64 != 1)
                return Fail(3, "snapshot and tail boundary disagree");
            var changes = new BsonDocument { { "gold", 400 }, { "item", 5 } };
            if (await store.Commit(roleId, owner.Epoch, 0, id, "buy:3", changes) != 1)
                return Fail(4, "compaction discarded the last receipt");
            try
            {
                await store.Commit(roleId, owner.Epoch, 0, id, "buy:6", changes);
                return Fail(5, "different intent reused a receipt");
            }
            catch (InvalidOperationException) { }

            // Fencing preserves the durable decision and excludes old and duplicate handoffs.
            var next = await store.AdvanceEpoch(roleId, owner.Epoch);
            await store.VerifyHead(roleId, next.Epoch, next.Version);
            try
            {
                await store.VerifyHead(roleId, owner.Epoch, next.Version);
                return Fail(11, "a superseded owner served a strong read");
            }
            catch (InvalidOperationException) { }
            if (next.LastOperationEpoch != owner.Epoch || next.LastOperationId != id)
                return Fail(6, "handoff lost the preceding owner's receipt");
            try
            {
                await store.Commit(roleId, owner.Epoch, 1, "late", "late", changes);
                return Fail(7, "old writer committed after handoff");
            }
            catch (InvalidOperationException) { }
            try
            {
                await store.Open(roleId, 1, initial);
                return Fail(8, "replayed admission took over the role");
            }
            catch (InvalidOperationException) { }

            // Cross the automatic fold boundary, including a deletion and a subsequent update.
            for (int n = 0; n < 66; ++n)
            {
                var update = new BsonDocument { { "gold", 401 + n }, { "item", BsonNull.Value } };
                await store.Commit(roleId, next.Epoch, 1 + n, $"settle-{n}", "settle", update);
            }
            raw = await store.Collection.Find(filter).FirstOrDefaultAsync();
            state = await store.Load(roleId);
            if (raw["SnapshotVersion"].AsInt64 <= 1 || state.Version != 67 || state.State.Contains("item") ||
                state.State["gold"].AsInt32 != 466) return Fail(9, "automatic fold lost an update or replayed a deletion incorrectly");

            // A missing final entry must not be mistaken for a valid snapshot.
            await store.Collection.UpdateOneAsync(filter, Builders<BsonDocument>.Update.Inc("Version", 1L));
            try
            {
                await store.Load(roleId);
                return Fail(10, "restore accepted a truncated journal");
            }
            catch (System.IO.InvalidDataException) { }
            return ErrorCode.ERR_Success;
        }

        private static async ETTask Attempt(RoleJournalStore store, long roleId, long epoch, string id, List<string> winners)
        {
            try
            {
                await store.Commit(roleId, epoch, 0, id, "buy:3", new BsonDocument { { "gold", 400 }, { "item", 5 } });
                winners.Add(id);
            }
            catch (InvalidOperationException) { }
        }

        private static int Fail(int code, string reason)
        {
            Log.Console($"Role journal recovery test failed: {reason}");
            return code;
        }
    }
}
