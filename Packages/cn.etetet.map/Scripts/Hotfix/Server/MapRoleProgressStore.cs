using System;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Server
{
    [FriendOf(typeof(MapInstanceLeaseComponent))]
    [FriendOf(typeof(MapWriterComponent))]
    [FriendOf(typeof(UnitGateInfoComponent))]
    public static class MapRoleProgressStore
    {
        public static IMongoCollection<BsonDocument> Collection(Scene scene)
        {
            return GateSessionOwnership.Collection(scene);
        }

        public static async ETTask<BsonDocument> BeginEntry(Unit unit, long epoch)
        {
            // Gate serializes entry per player. An unplaced staging writer can be replaced after a lost reply:
            // rotating its token fences any late prepare, and a prepared Move or published map prevents takeover.
            BsonDocument filter = GateSessionOwnership.ActiveRoleFilter(unit.Id, epoch).Add("Move", new BsonDocument("$exists", false));
            filter.Add("$or", new BsonArray
            {
                new BsonDocument("EntryEpoch", new BsonDocument("$exists", false)),
                new BsonDocument("EntryEpoch", new BsonDocument("$lt", epoch)),
                new BsonDocument("EntryEpoch", epoch).Add("MapActor", "").Add("MapLease", 0L).Add("MapMembership", 0L)
            });
            long token = IdGenerater.Instance.GenerateId();
            BsonDocument fields = new() { { "EntryEpoch", epoch }, { "MapWriter", token }, { "MapActor", "" }, { "MapLease", 0L }, { "MapMembership", 0L } };
            BsonDocument row = await GateSessionOwnership.Collection(unit.Root()).FindOneAndUpdateAsync(filter,
                    new BsonDocument("$set", fields),
                    new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After });
            if (row == null)
            {
                throw new InvalidOperationException("role entry already acquired or gate session expired");
            }
            return row;
        }

        public static BsonDocument WriterFilter(Unit unit)
        {
            long epoch = unit.GetComponent<UnitGateInfoComponent>().SessionEpoch;
            long token = unit.GetComponent<MapWriterComponent>().Token;
            if (token == 0 || !MapInstanceLeaseHelper.CanServe(unit.Root()))
            {
                throw new InvalidOperationException("inactive map writer");
            }
            return GateSessionOwnership.ActiveRoleFilter(unit.Id, epoch).Add("MapWriter", token);
        }

        public static async ETTask Activate(Unit unit, string safeMap)
        {
            long nextToken = unit.GetComponent<MapWriterComponent>().PendingMove;
            if (nextToken == 0) throw new InvalidOperationException("durable target is missing move id");
            Scene root = unit.Root();
            if (!MapInstanceLeaseHelper.CanServe(root)) throw new InvalidOperationException("map instance lease expired");
            long leaseId = root.GetComponent<MapInstanceLeaseComponent>()?.LeaseId ?? 0;
            BsonDocument changes = new()
            {
                { "MapWriter", nextToken }, { "MapActor", unit.GetActorId().ToString() }, { "MapLease", leaseId },
                { "Move.Destination", unit.GetActorId().ToString() }, { "Move.DestinationId", unit.GetActorId().ToBsonDocument() }
            };
            if (safeMap != null)
            {
                changes.Add("Move.SafeMap", safeMap);
            }
            EntityRef<MapWriterComponent> writerRef = unit.GetComponent<MapWriterComponent>();
            long roleId = unit.Id;
            long gateEpoch = unit.GetComponent<UnitGateInfoComponent>().SessionEpoch;
            string actor = unit.GetActorId().ToString();
            var rows = GateSessionOwnership.Collection(root);
            var filter = WriterFilter(unit).Add("Move.Id", nextToken).Add("Move.Target", root.GetActorId().ToString()).Add("Move.Destination", "");
            UpdateResult result = await rows.UpdateOneAsync(filter,
                    new BsonDocument("$set", changes));
            if (result.MatchedCount != 1)
            {
                // The first acknowledgement may have been lost after the destination was durably recorded.
                var replay = GateSessionOwnership.ActiveRoleFilter(roleId, gateEpoch)
                        .Add("MapWriter", nextToken).Add("MapActor", actor);
                if (await rows.Find(replay).FirstOrDefaultAsync() == null)
                    throw new RpcException(ErrorCode.ERR_Cancel, "Map activation rejected by current owner");
            }
            MapWriterComponent writer = writerRef;
            if (writer == null) throw new InvalidOperationException("map unit disposed during activation");
            writer.Token = nextToken;
        }

        public static async ETTask<bool> IsActiveBinding(Unit unit, long epoch)
        {
            return await ReadBinding(unit, epoch) != null;
        }

        public static async ETTask<BsonDocument> ReadBinding(Unit unit, long epoch)
        {
            MapWriterComponent writer = unit.GetComponent<MapWriterComponent>();
            if (writer == null || epoch <= 0 || !MapInstanceLeaseHelper.CanServe(unit.Root())) return null;
            long expected = writer.Incoming && writer.PendingMove != 0 ? writer.PendingMove : writer.Token;
            if (expected == 0) return null;
            BsonDocument filter = GateSessionOwnership.ActiveRoleFilter(unit.Id, epoch)
                    .Add("MapWriter", expected).Add("MapActor", unit.GetActorId().ToString()).Add("Move", new BsonDocument("$exists", false));
            return await GateSessionOwnership.Collection(unit.Root()).Find(filter).FirstOrDefaultAsync();
        }

        public static async ETTask<bool> IsObsoleteCandidate(Unit unit)
        {
            var writer = unit.GetComponent<MapWriterComponent>();
            long pending = writer.PendingMove;
            if (pending == 0 && writer.Token == 0) return false;
            var filter = new BsonDocument("RoleId", unit.Id)
                    .Add("MapActor", new BsonDocument("$ne", unit.GetActorId().ToString()))
                    .Add("Move.Id", new BsonDocument("$ne", pending == 0 ? writer.Token : pending));
            if (pending == 0) filter.Add("MapWriter", new BsonDocument("$ne", writer.Token));
            return await GateSessionOwnership.Collection(unit.Root()).Find(filter).FirstOrDefaultAsync() != null;
        }

        public static async ETTask<bool> RetireExpiredWriter(Scene root, long roleId, long epoch, ActorId oldActor)
        {
            string actor = oldActor.ToString();
            var rows = GateSessionOwnership.Collection(root);
            BsonDocument filter = GateSessionOwnership.ActiveRoleFilter(roleId, epoch)
                    .Add("MapActor", actor).Add("Move", new BsonDocument("$exists", false));
            EntityRef<Scene> rootRef = root;
            BsonDocument row = await rows.Find(filter).FirstOrDefaultAsync();
            if (row == null || !row.TryGetValue("MapLease", out BsonValue lease) || lease.AsInt64 == 0) return false;

            root = rootRef;
            if (root == null || !await MapInstanceLeaseHelper.HasExpired(root, lease.AsInt64)) return false;
            filter.Add("MapLease", lease.AsInt64).Add("MapWriter", row["MapWriter"]);
            // Leave actor and lease in place until Location releases exactly this destination.
            // A caller can finish an interrupted release; a new entry atomically clears both fields.
            UpdateResult retired = await rows.UpdateOneAsync(filter,
                    new BsonDocument("$set", new BsonDocument { { "MapWriter", 0L }, { "EntryEpoch", 0L }, { "MapMembership", 0L } }).Add("$unset", new BsonDocument("PendingAdmission", 1)));
            return retired.MatchedCount == 1;
        }

        public static async ETTask FinishQuest(Unit unit, int questId)
        {
            BsonDocument owner = WriterFilter(unit).Add("Move", new BsonDocument("$exists", false));
            UpdateResult result = await GateSessionOwnership.Collection(unit.Root()).UpdateOneAsync(owner,
                    new BsonDocument("$addToSet", new BsonDocument("FinishedQuests", questId)));
            if (result.MatchedCount != 1)
            {
                throw new InvalidOperationException("quest completion rejected by current owner");
            }
        }
    }
}