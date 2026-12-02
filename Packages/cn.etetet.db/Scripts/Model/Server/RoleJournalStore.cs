using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Server
{
    /// <summary>一个区服数据库的角色日志集合。集合句柄可并发使用。</summary>
    [EnableClass]
    public sealed class RoleJournalStore
    {
        public readonly IMongoCollection<BsonDocument> Collection;

        public RoleJournalStore(IMongoDatabase database)
        {
            Collection = database.GetCollection<BsonDocument>("RoleJournal")
                    .WithReadPreference(ReadPreference.Primary)
                    .WithReadConcern(ReadConcern.Majority)
                    .WithWriteConcern(WriteConcern.WMajority.With(journal: true));
        }
    }
}
