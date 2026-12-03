using System;
using System.Threading;
using System.Threading.Tasks;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace ET.Server
{
    [FriendOf(typeof(DBComponent))]
    public static class LocationFenceStore
    {
        private static TransactionOptions Options()
        {
            return new TransactionOptions(ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority);
        }

        public static async ETTask Initialize(DBComponent db, int zone)
        {
            IMongoCollection<BsonDocument> leases = db.database.GetCollection<BsonDocument>(LocationPersistenceConst.LeaseCollection)
                    .WithWriteConcern(WriteConcern.WMajority);
            EntityRef<DBComponent> dbRef = db;
            await db.CreateCollection(LocationPersistenceConst.LeaseCollection);
            db = dbRef;
            await db.CreateCollection(LocationPersistenceConst.RouteCollection);
            var key = new BsonDocument("_id", zone);
            var initial = new BsonDocument { { "Epoch", 0L }, { "Until", new BsonDateTime(0L) } };
            try
            {
                await leases.UpdateOneAsync(key, new BsonDocument("$setOnInsert", initial), new UpdateOptions { IsUpsert = true });
            }
            catch (MongoWriteException e) when (e.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                // Two candidates may initialize the same fixed lease row concurrently.
                if (await leases.WithReadConcern(ReadConcern.Majority).Find(key).FirstOrDefaultAsync() == null) throw;
            }
        }

        public static async ETTask<(long Epoch, LocationInfo Route)> Read(DBComponent db, string boot, int zone, long key)
        {
            var leases = db.database.GetCollection<BsonDocument>(LocationPersistenceConst.LeaseCollection);
            var routes = db.database.GetCollection<BsonDocument>(LocationPersistenceConst.RouteCollection);
            var sameOwner = new BsonDocument("$eq", new BsonArray { "$Owner", boot });
            var live = new BsonDocument("$gt", new BsonArray { "$Until", "$$NOW" });
            var expired = new BsonDocument("$lte", new BsonArray { "$Until", "$$NOW" });
            var eligible = new BsonDocument
            {
                { "_id", zone }, { "$expr", new BsonDocument("$or", new BsonArray { sameOwner, expired }) }
            };
            var fields = new BsonDocument
            {
                { "Owner", boot },
                { "Epoch", new BsonDocument("$cond", new BsonArray
                    {
                        new BsonDocument("$and", new BsonArray { sameOwner, live }),
                        "$Epoch", new BsonDocument("$add", new BsonArray { "$Epoch", 1L })
                    }) },
                { "Until", new BsonDocument("$add", new BsonArray { "$$NOW", LocationPersistenceConst.LeaseMilliseconds }) },
                { "Sequence", new BsonDocument("$add", new BsonArray
                    {
                        new BsonDocument("$ifNull", new BsonArray { "$Sequence", 0L }), 1L
                    }) }
            };
            PipelineDefinition<BsonDocument, BsonDocument> stages = new[] { new BsonDocument("$set", fields) };
            var update = Builders<BsonDocument>.Update.Pipeline(stages);

            using IClientSessionHandle session = await db.mongoClient.StartSessionAsync();
            (long epoch, BsonDocument route) = await session.WithTransactionAsync(async (transaction, token) =>
            {
                var lease = await leases.FindOneAndUpdateAsync(transaction, eligible, update,
                        new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After }, token);
                if (lease == null)
                {
                    throw new RpcException(ErrorCode.ERR_LocationFollowerRejected, "Another Location holds the zone lease");
                }
                var row = await routes.Find(transaction, new BsonDocument("_id", key)).FirstOrDefaultAsync(token);
                return (lease["Epoch"].AsInt64, row);
            }, Options());
            return (epoch, route == null ? null : BsonSerializer.Deserialize<LocationInfo>(route));
        }

        public static async ETTask Write(DBComponent db, string boot, int zone, long epoch, long key, BsonDocument replacement,
                string expectedRevision = null, Func<IClientSessionHandle, CancellationToken, Task> commit = null)
        {
            var leases = db.database.GetCollection<BsonDocument>(LocationPersistenceConst.LeaseCollection);
            var routes = db.database.GetCollection<BsonDocument>(LocationPersistenceConst.RouteCollection);
            var owner = new BsonDocument
            {
                { "_id", zone }, { "Owner", boot }, { "Epoch", epoch },
                { "$expr", new BsonDocument("$gt", new BsonArray { "$Until", "$$NOW" }) }
            };
            var route = new BsonDocument("_id", key).Add("RouteRevision", (BsonValue)expectedRevision ?? BsonNull.Value);
            // Tombstones keep an absent route distinguishable from a route deleted since an old reader fetched it.
            replacement ??= new BsonDocument("_id", key);
            replacement["RouteRevision"] = Guid.NewGuid().ToString("N");
            using IClientSessionHandle session = await db.mongoClient.StartSessionAsync();
            await session.WithTransactionAsync(async (transaction, token) =>
            {
                UpdateResult permission = await leases.UpdateOneAsync(transaction, owner,
                        new BsonDocument("$inc", new BsonDocument("Sequence", 1L)), cancellationToken: token);
                if (permission.MatchedCount != 1)
                {
                    throw new RpcException(ErrorCode.ERR_LocationFollowerRejected, "Location write epoch expired or superseded");
                }
                ReplaceOneResult changed;
                try
                {
                    changed = await routes.ReplaceOneAsync(transaction, route, replacement,
                            new ReplaceOptions { IsUpsert = expectedRevision == null }, token);
                }
                catch (MongoWriteException e) when (e.WriteError?.Category == ServerErrorCategory.DuplicateKey)
                {
                    throw new RpcException(ErrorCode.ERR_LocationGetRetry, "Location route was created by another request");
                }
                if (changed.MatchedCount == 0 && changed.UpsertedId == null)
                {
                    throw new RpcException(ErrorCode.ERR_LocationGetRetry, "Location route revision changed");
                }
                if (commit != null) await commit(transaction, token);
                return true;
            }, Options());
        }
    }
}
