using System;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Server
{
    public static class AccountRoleHelper
    {
        private const string CollectionName = "AccountRole";
        private const string RoleIdField = "RoleId";
        private const string AdmissionField = "Admission";

        // 账号是区库内的唯一主键。每次新会话获准登录都颁发更大的 Admission，允许中间跳号。
        public static async ETTask<(long RoleId, long Admission)> Admit(PlayerComponent players, string account)
        {
            Scene root = players.Root();
            DBComponent db = root.GetComponent<DBManagerComponent>().GetZoneDB(root.Fiber().Zone);
            IMongoCollection<BsonDocument> roles = db.database.GetCollection<BsonDocument>(CollectionName)
                    .WithReadPreference(ReadPreference.Primary)
                    .WithWriteConcern(WriteConcern.WMajority.With(journal: true));

            if (!players.AccountRoleIndexReady)
            {
                EntityRef<PlayerComponent> playersRef = players;
                var index = new CreateIndexModel<BsonDocument>(
                    Builders<BsonDocument>.IndexKeys.Ascending(RoleIdField), new CreateIndexOptions { Unique = true });
                await roles.Indexes.CreateOneAsync(index);
                players = playersRef;
                if (players == null)
                {
                    throw new InvalidOperationException("Gate closed during account role initialization.");
                }
                players.AccountRoleIndexReady = true;
            }

            var filter = Builders<BsonDocument>.Filter.Eq("_id", account);
            var update = Builders<BsonDocument>.Update
                    .SetOnInsert(RoleIdField, IdGenerater.Instance.GenerateId())
                    .Inc(AdmissionField, 1L);
            var options = new FindOneAndUpdateOptions<BsonDocument> { IsUpsert = true, ReturnDocument = ReturnDocument.After };
            BsonDocument record;
            try
            {
                record = await roles.FindOneAndUpdateAsync(filter, update, options);
            }
            catch (MongoCommandException e) when (e.Code == 11000)
            {
                // 并发首次创建：只接受相同账号的获胜记录，不得使用发生冲突的其他账号的 RoleId。
                options.IsUpsert = false;
                record = await roles.FindOneAndUpdateAsync(filter, update, options);
                if (record == null)
                {
                    throw;
                }
            }
            return (record[RoleIdField].AsInt64, record[AdmissionField].AsInt64);
        }
    }
}
