using System;
using ET.Server;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Test
{
    public class Login_GateLeaseTakeover_Test : ATestHandler
    {
        public override async ETTask<int> Handle(TestContext context)
        {
            await using TestFiberScope scope = await TestFiberScope.Create(context.Fiber, SceneType.TestEmpty, nameof(Login_GateLeaseTakeover_Test));
            Scene root = scope.TestFiber.Root;
            EntityRef<Scene> rootRef = root;
            root.AddComponent<DBManagerComponent>();
            root.AddComponent<GateSessionKeyComponent>().BootId = "gate-A";
            IMongoCollection<BsonDocument> rows = GateSessionOwnership.Collection(root);
            string account = Guid.NewGuid().ToString("N");
            var identity = new BsonDocument("_id", account);
            try
            {
                if (!await RealmCredentials.Authenticate(rootRef, account, "first password")) return 1;
                if (await RealmCredentials.Authenticate(rootRef, account, "second password")) return 2;
                long key = await GateSessionOwnership.Claim(rootRef, account, 1, 11, false);
                if (key != 11 || await GateSessionOwnership.Claim(rootRef, account, 1, 12, false) != 11) return 3;
                (long originalId, long oldEpoch) = await GateSessionOwnership.Consume(rootRef, account, key);
                if (originalId == 0 || oldEpoch <= 0) return 4;
                if ((await GateSessionOwnership.Consume(rootRef, account, key)).RoleId != 0) return 5;

                root = rootRef;
                root.GetComponent<GateSessionKeyComponent>().BootId = "gate-B";
                if (await GateSessionOwnership.Claim(rootRef, account, 2, 22, false) != 0) return 6;
                await rows.UpdateOneAsync(identity, new BsonDocument("$set", new BsonDocument("Until", new BsonDateTime(0L))));
                if (await GateSessionOwnership.Claim(rootRef, account, 2, 22, false) != 22) return 7;
                (long restoredId, long newEpoch) = await GateSessionOwnership.Consume(rootRef, account, 22);
                if (restoredId != originalId || newEpoch <= oldEpoch) return 8;
                await GateSessionOwnership.Relinquish(rootRef, account, oldEpoch);
                if (await GateSessionOwnership.FindLiveGate(rootRef, account) == null) return 9;
                await GateSessionOwnership.Relinquish(rootRef, account, newEpoch);
                if (await GateSessionOwnership.FindLiveGate(rootRef, account) != null) return 10;
                root = rootRef;
                root.GetComponent<GateSessionKeyComponent>().BootId = "gate-C";
                if (await GateSessionOwnership.Claim(rootRef, account, 3, 33, false) != 33) return 11;
                if ((await GateSessionOwnership.Consume(rootRef, account, 33)).RoleId != originalId) return 12;
                return ErrorCode.ERR_Success;
            }
            finally
            {
                await rows.DeleteOneAsync(identity);
            }
        }
    }
}