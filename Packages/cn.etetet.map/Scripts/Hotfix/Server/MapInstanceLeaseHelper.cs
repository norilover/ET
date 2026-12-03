using System;
using System.Diagnostics;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Server
{
    [FriendOf(typeof(MapInstanceLeaseComponent))]
    [FriendOf(typeof(DBComponent))]
    public static class MapInstanceLeaseHelper
    {
        private static IMongoCollection<BsonDocument> Collection(Scene root)
        {
            DBComponent db = root.GetComponent<DBManagerComponent>().GetZoneDB(root.Zone());
            return db.database.GetCollection<BsonDocument>(nameof(MapInstanceLeaseComponent))
                    .WithReadPreference(ReadPreference.Primary)
                    .WithReadConcern(ReadConcern.Majority)
                    .WithWriteConcern(WriteConcern.WMajority);
        }

        private static BsonDocument LiveFilter(long leaseId)
        {
            return new BsonDocument
            {
                { "_id", leaseId }, { "Retired", new BsonDocument("$ne", true) },
                { "$expr", new BsonDocument("$gt", new BsonArray { "$Until", "$$NOW" }) }
            };
        }

        public static async ETTask<bool> TouchForAdmission(IMongoDatabase database, IClientSessionHandle session, long leaseId)
        {
            var rows = database.GetCollection<BsonDocument>(nameof(MapInstanceLeaseComponent));
            UpdateResult result = await rows.UpdateOneAsync(session, LiveFilter(leaseId),
                    new BsonDocument("$inc", new BsonDocument("Admissions", 1L)));
            return result.MatchedCount == 1;
        }

        private static UpdateDefinition<BsonDocument> NextExpiry(MapHostLeaseClock host)
        {
            BsonDocument expiry = new("$add", new BsonArray { "$$NOW", MapInstanceLeaseComponent.LeaseMilliseconds });
            if (host != null) expiry = new BsonDocument("$min", new BsonArray { expiry, new BsonDateTime(host.UntilUnixMs) });
            PipelineDefinition<BsonDocument, BsonDocument> pipeline = new[]
            {
                new BsonDocument("$set", new BsonDocument("Until", expiry))
            };
            return Builders<BsonDocument>.Update.Pipeline(pipeline);
        }

        private static long Deadline(MapHostLeaseClock host)
        {
            long local = Stopwatch.GetTimestamp() + Stopwatch.Frequency * MapInstanceLeaseComponent.LeaseMilliseconds / 1000;
            return host == null ? local : Math.Min(local, host.Deadline);
        }

        public static bool CanServe(Scene root)
        {
            MapInstanceLeaseComponent lease = root.GetComponent<MapInstanceLeaseComponent>();
            var host = root.Fiber().GetSingleton<MapHostLeaseClock>();
            long now = Stopwatch.GetTimestamp();
            return (host == null || now < host.Deadline) && (lease == null || now < lease.Deadline);
        }

        public static async ETTask Start(Scene root)
        {
            MapInstanceLeaseComponent lease = root.AddComponent<MapInstanceLeaseComponent>();
            long leaseId = IdGenerater.Instance.GenerateId();
            lease.LeaseId = leaseId;
            EntityRef<MapInstanceLeaseComponent> leaseRef = lease;
            var host = root.Fiber().GetSingleton<MapHostLeaseClock>();
            IMongoCollection<BsonDocument> rows = Collection(root);
            await rows.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(
                    Builders<BsonDocument>.IndexKeys.Ascending("Until"), new CreateIndexOptions { ExpireAfter = TimeSpan.Zero }));
            // An expired document may be removed by Mongo's TTL monitor. This boot ID is never reused.
            long deadline = Deadline(host);
            BsonDocument unusedId = new BsonDocument("_id", leaseId).Add("Until", new BsonDocument("$exists", false));
            UpdateResult created = await rows.UpdateOneAsync(unusedId, NextExpiry(host), new UpdateOptions { IsUpsert = true });
            if (created.UpsertedId == null) throw new InvalidOperationException("duplicate map lease id");
            lease = leaseRef;
            if (lease == null) return;
            lease.Deadline = deadline;
            Renew(lease, rows, leaseId, host).Coroutine();
        }

        private static async ETTask Renew(MapInstanceLeaseComponent lease, IMongoCollection<BsonDocument> rows, long leaseId, MapHostLeaseClock host)
        {
            EntityRef<MapInstanceLeaseComponent> leaseRef = lease;
            while (true)
            {
                await lease.Root().TimerComponent.WaitAsync(MapInstanceLeaseComponent.LeaseMilliseconds / (host == null ? 3 : 8));
                lease = leaseRef;
                if (lease == null || Stopwatch.GetTimestamp() >= lease.Deadline) return;
                long deadline = Deadline(host);
                try
                {
                    UpdateResult result = await rows.UpdateOneAsync(LiveFilter(leaseId), NextExpiry(host));
                    lease = leaseRef;
                    if (lease == null || result.MatchedCount != 1) return;
                    lease.Deadline = deadline;
                }
                catch (MongoException e)
                {
                    Log.Warning($"map lease renewal failed: {leaseId} {e.GetType().Name}");
                    lease = leaseRef;
                    if (lease == null) return;
                }
            }
        }

        public static async ETTask<bool> HasExpired(Scene root, long leaseId)
        {
            // This primary-side operation contends with renewal. A secondary snapshot of an older
            // deadline must never authorize takeover. TTL removal leaves a non-renewable tombstone.
            BsonDocument previousExpiry = new("$ifNull", new BsonArray { "$Until", new BsonDateTime(0L) });
            BsonDocument expired = new("$lte", new BsonArray { previousExpiry, "$$NOW" });
            BsonDocument retired = new("$or", new BsonArray
            {
                new BsonDocument("$ifNull", new BsonArray { "$Retired", false }), expired
            });
            var fields = new BsonDocument { { "Retired", retired }, { "Until", previousExpiry } };
            PipelineDefinition<BsonDocument, BsonDocument> pipeline = new[] { new BsonDocument("$set", fields) };
            var options = new FindOneAndUpdateOptions<BsonDocument> { IsUpsert = true, ReturnDocument = ReturnDocument.After };
            BsonDocument row = await Collection(root).FindOneAndUpdateAsync(new BsonDocument("_id", leaseId),
                    Builders<BsonDocument>.Update.Pipeline(pipeline), options);
            return row["Retired"].AsBoolean;
        }
    }
}