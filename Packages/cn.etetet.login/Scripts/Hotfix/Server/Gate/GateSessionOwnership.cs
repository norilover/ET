using System;
using System.Security.Cryptography;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Server
{
    [FriendOf(typeof(DBComponent))]
    public static class GateSessionOwnership
    {
        private const string CollectionName = "GateRoleSession";

        public static IMongoCollection<BsonDocument> Collection(Scene root)
        {
            DBComponent db = root.GetComponent<DBManagerComponent>().GetZoneDB(root.Zone());
            return db.database.GetCollection<BsonDocument>(CollectionName)
                    .WithReadPreference(ReadPreference.Primary)
                    .WithReadConcern(ReadConcern.Majority)
                    .WithWriteConcern(WriteConcern.WMajority);
        }

        public static async ETTask EnsureRoleIndex(Scene root)
        {
            IMongoCollection<BsonDocument> rows = Collection(root);
            await rows.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(
                    Builders<BsonDocument>.IndexKeys.Ascending("RoleId"), new CreateIndexOptions { Unique = true }));
            await rows.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(
                    Builders<BsonDocument>.IndexKeys.Ascending("MapMembership").Ascending("RoleId")));
            await rows.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(
                    Builders<BsonDocument>.IndexKeys.Ascending("Boot").Ascending("Until")));
        }

        public static long NewTicket()
        {
            using RandomNumberGenerator random = RandomNumberGenerator.Create();
            byte[] bytes = new byte[sizeof(long)];
            long value;
            do
            {
                random.GetBytes(bytes);
                value = BitConverter.ToInt64(bytes, 0);
            }
            while (value == 0);
            return value;
        }

        private static BsonDocument LeaseFilter(string comparison)
        {
            return new BsonDocument("$expr", new BsonDocument(comparison, new BsonArray { "$Until", "$$NOW" }));
        }

        public static BsonDocument ActiveRoleFilter(long roleId, long epoch)
        {
            return LeaseFilter("$gt").Add("RoleId", roleId).Add("Epoch", epoch).Add("Active", true);
        }

        private static UpdateDefinition<BsonDocument> SetWithExpiry(BsonDocument fields, int milliseconds)
        {
            fields.Add("Until", new BsonDocument("$add", new BsonArray { "$$NOW", milliseconds }));
            PipelineDefinition<BsonDocument, BsonDocument> pipeline = new[] { new BsonDocument("$set", fields) };
            return Builders<BsonDocument>.Update.Pipeline(pipeline);
        }

        public static async ETTask<string> FindLiveGate(Scene root, string account)
        {
            BsonDocument filter = LeaseFilter("$gt").Add("_id", account);
            BsonDocument row = await Collection(root).Find(filter).Project(Builders<BsonDocument>.Projection.Include("Gate")).FirstOrDefaultAsync();
            return row?["Gate"].AsString;
        }

        public static async ETTask<BsonDocument> PreparedTicket(Scene root, string account, long attempt, string boot = null)
        {
            var filter = LeaseFilter("$gt").Add("_id", account).Add("Attempt", attempt).Add("Active", false);
            if (boot != null) filter.Add("Boot", boot);
            return await Collection(root).Find(filter)
                .Project(Builders<BsonDocument>.Projection.Include("Ticket").Include("Gate")).FirstOrDefaultAsync();
        }

        public static async ETTask<long> Claim(Scene root, string account, long attempt, long newTicket, bool draining)
        {
            IMongoCollection<BsonDocument> rows = Collection(root);
            string gate = root.Name;
            GateSessionKeyComponent tickets = root.GetComponent<GateSessionKeyComponent>();
            ++tickets.OwnershipRevision;
            string boot = tickets.BootId;
            // A live binding can only be replaced on its owner Gate. An unredeemed binding
            // stays exclusive to its original login attempt until its deadline.
            var sameOwner = new BsonDocument { { "Boot", boot }, { "Active", true }, { "Attempt", new BsonDocument("$ne", attempt) } };
            sameOwner.Add("$expr", new BsonDocument("$gt", new BsonArray { "$Until", "$$NOW" }));
            var eligible = new BsonArray { sameOwner };
            if (!draining) eligible.Add(LeaseFilter("$lte"));
            var filter = new BsonDocument { { "_id", account }, { "$or", eligible } };
            var set = new BsonDocument
            {
                { "Gate", new BsonDocument("$literal", gate) }, { "Boot", boot }, { "Active", false },
                { "Ticket", newTicket }, { "Attempt", attempt },
                { "Epoch", new BsonDocument("$add", new BsonArray { "$Epoch", 1L }) }
            };
            BsonDocument claimed = await rows.FindOneAndUpdateAsync(filter,
                    SetWithExpiry(set, GateSessionKeyComponent.TicketMilliseconds),
                    new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After,
                        Projection = Builders<BsonDocument>.Projection.Include("Ticket") });
            if (claimed != null) return claimed["Ticket"].AsInt64;

            // 查同一准备记录时使用已取得的 collection，避免异步返回后重新访问 Scene。
            BsonDocument replay = LeaseFilter("$gt").Add("_id", account).Add("Boot", boot).Add("Active", false).Add("Attempt", attempt);
            BsonDocument prepared = await rows.Find(replay).Project(Builders<BsonDocument>.Projection.Include("Ticket")).FirstOrDefaultAsync();
            return prepared == null ? 0L : prepared["Ticket"].AsInt64;
        }

        public static async ETTask<(long RoleId, long Epoch)> Consume(Scene root, string account, long key)
        {
            GateSessionKeyComponent tickets = root.GetComponent<GateSessionKeyComponent>();
            ++tickets.OwnershipRevision;
            string boot = tickets.BootId;
            BsonDocument filter = LeaseFilter("$gt").Add("_id", account).Add("Boot", boot).Add("Ticket", key).Add("Active", false);
            BsonDocument row = await Collection(root).FindOneAndUpdateAsync(filter,
                    SetWithExpiry(new BsonDocument("Active", true), GateSessionKeyComponent.LeaseMilliseconds),
                    new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After,
                        Projection = Builders<BsonDocument>.Projection.Include("RoleId").Include("Epoch") });
            return row == null ? (0L, 0L) : (row["RoleId"].AsInt64, row["Epoch"].AsInt64);
        }

        public static async ETTask<bool> HasLiveOwner(Scene root, string boot)
        {
            var filter = LeaseFilter("$gt").Add("Boot", boot);
            var rows = Collection(root);
            return await rows.Find(filter).Project(Builders<BsonDocument>.Projection.Include("_id")).FirstOrDefaultAsync() != null;
        }

        public static async ETTask Relinquish(Scene root, string account, long epoch)
        {
            if (epoch == 0) return;
            string boot = root.GetComponent<GateSessionKeyComponent>().BootId;
            var owner = new BsonDocument { { "_id", account }, { "Boot", boot }, { "Epoch", epoch }, { "Active", true } };
            var fields = new BsonDocument { { "Active", false }, { "Until", "$$NOW" }, { "Ticket", 0L } };
            PipelineDefinition<BsonDocument, BsonDocument> release = new[] { new BsonDocument("$set", fields) };
            await Collection(root).UpdateOneAsync(owner, Builders<BsonDocument>.Update.Pipeline(release));
        }

        // 未能确认交还时维持 drain 的在途计数。重试匹配原 epoch，因此新 Gate 可在租约到期后独立接管。
        public static async ETTask ReleaseDisconnected(Scene root, string account, long epoch)
        {
            EntityRef<Scene> rootRef = root;
            using var pending = GateAdmission.Track(root.GetComponent<GateSessionKeyComponent>());
            while (root != null)
            {
                try
                {
                    await Relinquish(root, account, epoch);
                    return;
                }
                catch (MongoException e)
                {
                    Log.Warning($"gate lease release pending: {e.GetType().Name}");
                }
                catch (TimeoutException)
                {
                    Log.Warning("gate lease release pending: database timeout");
                }
                root = rootRef;
                if (root == null) return;
                await root.TimerComponent.WaitAsync(GateSessionKeyComponent.AdmissionPollMs);
                root = rootRef;
            }
        }

        private static long Deadline()
        {
            return System.Diagnostics.Stopwatch.GetTimestamp() +
                    System.Diagnostics.Stopwatch.Frequency * GateSessionKeyComponent.LeaseMilliseconds / 1000;
        }

        public static long StartLeaseRequest()
        {
            // Start before issuing the database write so this local deadline cannot be
            // extended by a delayed reply. The database also checks its own clock.
            return Deadline();
        }

        public static bool IsCurrent(Session session)
        {
            SessionPlayerComponent binding = session?.GetComponent<SessionPlayerComponent>();
            PlayerSessionComponent owner = binding?.Player?.GetComponent<PlayerSessionComponent>();
            return owner != null && owner.Session == session && owner.SessionEpoch == binding.SessionEpoch &&
                    (owner.SessionEpoch == 0 || System.Diagnostics.Stopwatch.GetTimestamp() < owner.LeaseDeadline);
        }

        public static async ETTask Renew(Scene root, Session session, string account, long epoch)
        {
            EntityRef<Scene> rootRef = root;
            EntityRef<Session> sessionRef = session;
            string boot = root.GetComponent<GateSessionKeyComponent>().BootId;
            IMongoCollection<BsonDocument> rows = Collection(root);
            while (true)
            {
                root = rootRef;
                if (root == null) return;
                await root.TimerComponent.WaitAsync(GateSessionKeyComponent.LeaseMilliseconds / 3);
                session = sessionRef;
                if (session == null || !IsCurrent(session)) break;
                long deadline = StartLeaseRequest();
                BsonDocument filter = LeaseFilter("$gt").Add("_id", account).Add("Boot", boot).Add("Epoch", epoch).Add("Active", true);
                try
                {
                    UpdateResult result = await rows.UpdateOneAsync(filter,
                            SetWithExpiry(new BsonDocument(), GateSessionKeyComponent.LeaseMilliseconds));
                    session = sessionRef;
                    if (result.MatchedCount != 1 || session == null || !IsCurrent(session)) break;
                    session.GetComponent<SessionPlayerComponent>().Player.GetComponent<PlayerSessionComponent>().LeaseDeadline = deadline;
                }
                catch (MongoException e)
                {
                    Log.Warning($"gate session lease renewal failed: {e.GetType().Name}");
                    break;
                }
            }
            session = sessionRef;
            session?.Dispose();
        }
    }
}