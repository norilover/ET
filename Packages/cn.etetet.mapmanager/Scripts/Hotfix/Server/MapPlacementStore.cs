using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Server
{
    [FriendOf(typeof(DBComponent))]
    public static class MapPlacementStore
    {
        private static IMongoDatabase Database(Scene root)
        {
            return root.GetComponent<DBManagerComponent>().GetZoneDB(root.Zone()).database;
        }

        private static IMongoCollection<BsonDocument> Rows(IMongoDatabase db, string name)
        {
            return db.GetCollection<BsonDocument>(name).WithReadPreference(ReadPreference.Primary)
                    .WithReadConcern(ReadConcern.Majority).WithWriteConcern(WriteConcern.WMajority);
        }

        private static BsonDocument Key(string map, long id) => new() { { "Map", map }, { "Id", id } };

        private static BsonDocument Live(string boot, long epoch)
        {
            return new BsonDocument
            {
                { "_id", "allocator" }, { "Boot", boot }, { "Epoch", epoch },
                { "$expr", new BsonDocument("$gt", new BsonArray { "$Until", "$$NOW" }) }
            };
        }

        public static async ETTask<long> AcquireOrRenew(Scene root, string boot)
        {
            IMongoCollection<BsonDocument> leases = Rows(Database(root), "MapAllocator");
            var id = new BsonDocument("_id", "allocator");
            try
            {
                await leases.UpdateOneAsync(id, new BsonDocument("$setOnInsert",
                        new BsonDocument { { "Epoch", 0L }, { "Boot", "" }, { "Until", new BsonDateTime(0L) } }), new UpdateOptions { IsUpsert = true });
            }
            catch (MongoWriteException e) when (e.WriteError.Category == ServerErrorCategory.DuplicateKey) { }
            var expired = new BsonDocument("$lte", new BsonArray { "$Until", "$$NOW" });
            var eligible = new BsonDocument { { "_id", "allocator" }, { "$or", new BsonArray
            {
                new BsonDocument("Boot", boot), new BsonDocument("$expr", expired)
            } } };
            var advanced = new BsonDocument("$add", new BsonArray { "$Epoch", 1L });
            var fields = new BsonDocument
            {
                { "Epoch", new BsonDocument("$cond", new BsonArray { expired, advanced, "$Epoch" }) },
                { "Boot", boot }, { "Until", new BsonDocument("$add", new BsonArray { "$$NOW", MapManagerComponent.LeaseMs }) }
            };
            PipelineDefinition<BsonDocument, BsonDocument> pipeline = new[] { new BsonDocument("$set", fields) };
            BsonDocument lease = await leases.FindOneAndUpdateAsync(eligible, Builders<BsonDocument>.Update.Pipeline(pipeline),
                    new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After });
            return lease == null ? 0 : lease["Epoch"].AsInt64;
        }

        public static async ETTask<(string Boot, long Epoch)> CurrentLeader(Scene root)
        {
            var live = new BsonDocument("_id", "allocator").Add("$expr", new BsonDocument("$gt", new BsonArray { "$Until", "$$NOW" }));
            var row = await Rows(Database(root), "MapAllocator").Find(live).FirstOrDefaultAsync();
            return row == null ? (null, 0L) : (row["Boot"].AsString, row["Epoch"].ToInt64());
        }

        // A draining allocator can extend only its existing unexpired term or pass it
        // directly to the selected candidate. Seeing a drain marker never starts a new election.
        public static async ETTask<bool> MaintainOrHandOff(Scene root, string owner, long epoch, string target)
        {
            var fields = new BsonDocument("Until", new BsonDocument("$add", new BsonArray { "$$NOW", MapManagerComponent.LeaseMs }));
            if (target != null)
            {
                fields.Add("Boot", target);
                fields.Add("Epoch", new BsonDocument("$add", new BsonArray { "$Epoch", 1L }));
            }
            PipelineDefinition<BsonDocument, BsonDocument> pipeline = new[] { new BsonDocument("$set", fields) };
            var result = await Rows(Database(root), "MapAllocator").UpdateOneAsync(Live(owner, epoch), Builders<BsonDocument>.Update.Pipeline(pipeline));
            return result.MatchedCount == 1;
        }

        internal static async ETTask Commit(Scene root, Func<IMongoCollection<BsonDocument>, IClientSessionHandle, Task> apply)
        {
            MapManagerComponent manager = root.GetComponent<MapManagerComponent>();
            if (!manager.AcceptsWork()) throw new RpcException(ErrorCode.ERR_Cancel, "Inactive map allocator.");
            var lease = Live(manager.Boot, manager.Epoch);
            IMongoDatabase database = Database(root);
            IMongoCollection<BsonDocument> leases = Rows(database, "MapAllocator");
            IMongoCollection<BsonDocument> rows = Rows(database, "MapPlacement");
            using IClientSessionHandle session = await database.Client.StartSessionAsync();
            var options = new TransactionOptions(readConcern: ReadConcern.Snapshot, readPreference: ReadPreference.Primary, writeConcern: WriteConcern.WMajority);
            await session.WithTransactionAsync(async (transaction, cancel) =>
            {
                UpdateResult fenced = await leases.UpdateOneAsync(transaction, lease, new BsonDocument("$inc", new BsonDocument("Writes", 1L)),
                        cancellationToken: cancel);
                if (fenced.MatchedCount == 0) throw new RpcException(ErrorCode.ERR_Cancel, "Map allocator lease changed.");
                await apply(rows, transaction);
                return true;
            }, options);
        }

        public static async ETTask<long> StartHost(Scene root, string boot)
        {
            var rows = Rows(Database(root), "MapHostLease");
            // A boot can be inserted once. An expired boot must never be renewed.
            PipelineDefinition<BsonDocument, BsonDocument> fields = new[] { new BsonDocument("$set",
                    new BsonDocument("Until", new BsonDocument("$add", new BsonArray { "$$NOW", MapManagerComponent.LeaseMs }))) };
            var filter = new BsonDocument("_id", boot).Add("Until", new BsonDocument("$exists", false));
            var result = await rows.FindOneAndUpdateAsync(filter, Builders<BsonDocument>.Update.Pipeline(fields),
                    new FindOneAndUpdateOptions<BsonDocument> { IsUpsert = true, ReturnDocument = ReturnDocument.After });
            return result["Until"].AsBsonDateTime.MillisecondsSinceEpoch;
        }

        private static BsonDocument LiveHost(string boot)
        {
            return new BsonDocument("_id", boot).Add("Retired", new BsonDocument("$ne", true))
                    .Add("$expr", new BsonDocument("$gt", new BsonArray { "$Until", "$$NOW" }));
        }

        public static async ETTask<long> RenewHost(Scene root, string boot)
        {
            PipelineDefinition<BsonDocument, BsonDocument> fields = new[] { new BsonDocument("$set",
                    new BsonDocument("Until", new BsonDocument("$add", new BsonArray { "$$NOW", MapManagerComponent.LeaseMs }))) };
            var result = await Rows(Database(root), "MapHostLease").FindOneAndUpdateAsync(LiveHost(boot),
                    Builders<BsonDocument>.Update.Pipeline(fields), new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After });
            return result == null ? 0 : result["Until"].AsBsonDateTime.MillisecondsSinceEpoch;
        }

        public static async ETTask<bool> RetiredHost(Scene root, string boot)
        {
            var expired = new BsonDocument("_id", boot).Add("$expr", new BsonDocument("$lte", new BsonArray { "$Until", "$$NOW" }));
            return (await Rows(Database(root), "MapHostLease").UpdateOneAsync(expired,
                    new BsonDocument("$set", new BsonDocument("Retired", true)))).MatchedCount == 1;
        }

        public static async ETTask<bool> Owns(Scene root, string map, long id, long token, string boot)
        {
            var filter = new BsonDocument { { "_id", Key(map, id) }, { "Token", token }, { "Boot", boot }, { "Closing", false } };
            return (await Rows(Database(root), "MapPlacement").Find(filter).FirstOrDefaultAsync()) != null;
        }

        public static async ETTask<bool> StillAssigned(Scene root, long token, string boot)
        {
            var live = new BsonDocument("Token", token).Add("Boot", boot).Add("Closing", false);
            return await Rows(Database(root), "MapPlacement").Find(live).Project(Builders<BsonDocument>.Projection.Include("_id")).FirstOrDefaultAsync() != null;
        }

        public static async ETTask<bool> CanRemove(Scene root, long token, string boot)
        {
            var filter = new BsonDocument { { "Token", token }, { "Boot", boot }, { "Closing", true } };
            return (await Rows(Database(root), "MapPlacement").Find(filter).FirstOrDefaultAsync()) != null;
        }

        public static async ETTask<(long MapId, long Token, bool Granted)> Lookup(Scene root, long allocation, string map, long requested, long player)
        {
            BsonDocument result = await Rows(Database(root), "MapAllocation").Find(new BsonDocument("_id", allocation)).FirstOrDefaultAsync();
            if (result == null) return (0L, 0L, false);
            if (result["Name"].AsString != map || result["Requested"].AsInt64 != requested || result["Player"].AsInt64 != player)
                throw new System.ArgumentException("Allocation id reused with different parameters.");
            return (result["MapId"].AsInt64, result["Token"].AsInt64, result.GetValue("Granted", false).AsBoolean);
        }

        public static async ETTask Reserve(Scene root, string map, MapCopy copy, long allocation, long requested, long player)
        {
            ActorId host = copy.HostActor;
            var row = new BsonDocument
            {
                { "_id", Key(map, copy.Id) }, { "Token", copy.CreationId }, { "Boot", copy.HostBoot },
                { "HostName", copy.HostName }, { "IP", host.Address.IP }, { "Port", host.Address.Port },
                { "HostFiber", host.FiberInstanceId.Fiber }, { "HostInstance", host.FiberInstanceId.InstanceId },
                { "Closing", false }, { "Fiber", 0L }, { "Waiting", new BsonArray() }, { "Players", new BsonArray() }
            };
            var filter = new BsonDocument { { "_id", Key(map, copy.Id) }, { "Token", copy.CreationId }, { "Closing", false } };
            long mapId = copy.Id;
            long token = copy.CreationId;
            long lease = copy.MapLease;
            var roles = MapRoleProgressStore.Collection(root);
            await Commit(root, async (rows, tx) =>
            {
                bool member = await TouchAdmission(roles, tx, allocation, player, token, lease);
                await rows.UpdateOneAsync(tx, filter, new BsonDocument("$setOnInsert", row), new UpdateOptions { IsUpsert = true });
                if (allocation != 0)
                {
                    var intent = new BsonDocument { { "_id", allocation }, { "Name", map }, { "Player", player }, { "Requested", requested } };
                    intent.Add("$or", new BsonArray { new BsonDocument("Token", 0L), new BsonDocument("MapId", mapId).Add("Token", token) });
                    var binding = new BsonDocument("MapId", mapId).Add("Token", token);
                    await rows.Database.GetCollection<BsonDocument>("MapAllocation").UpdateOneAsync(tx, intent,
                            new BsonDocument("$set", binding), new UpdateOptions { IsUpsert = true });
                }
                if (player != 0 && !member)
                {
                    var newArrival = new BsonDocument("Token", token).Add("Closing", false);
                    await rows.UpdateOneAsync(tx, newArrival, new BsonDocument("$addToSet", new BsonDocument("Waiting", player))
                            .Add("$pull", new BsonDocument("Players", player)));
                }
            });
        }

        public static async ETTask ReleaseUngrant(MapCopy copy, long allocation, long player)
        {
            if (copy.CreationId == 0 || allocation == 0) return;
            long token = copy.CreationId;
            var roles = MapRoleProgressStore.Collection(copy.Root());
            EntityRef<MapCopy> copyRef = copy;
            bool released = false;
            await Commit(copy.Root(), async (placements, tx) =>
            {
                released = false;
                var operation = new BsonDocument("_id", allocation).Add("Token", token).Add("Player", player)
                        .Add("Granted", new BsonDocument("$ne", true));
                var unbind = new BsonDocument("$set", new BsonDocument("MapId", 0L).Add("Token", 0L));
                if ((await placements.Database.GetCollection<BsonDocument>("MapAllocation").UpdateOneAsync(tx, operation, unbind)).MatchedCount == 0) return;
                if (player == 0) return;
                var role = new BsonDocument("RoleId", player).Add("PendingAdmission.Id", allocation);
                if ((await roles.UpdateOneAsync(tx, role, new BsonDocument("$inc", new BsonDocument("RosterRevision", 1L)))).MatchedCount == 0) return;
                await placements.UpdateOneAsync(tx, new BsonDocument("Token", token),
                        new BsonDocument("$pull", new BsonDocument("Waiting", player)));
                released = true;
            });
            copy = copyRef;
            if (released && copy != null)
            {
                copy.WaitAllocations.Remove(player);
                copy.WaitEnterPlayer.Remove(player);
            }
        }

        private static async Task<bool> TouchAdmission(IMongoCollection<BsonDocument> roles, IClientSessionHandle tx,
            long allocation, long player, long token, long lease)
        {
            if (player == 0) return false;
            var identity = new BsonDocument("RoleId", player).Add("MapMembership", new BsonDocument("$exists", true));
            BsonDocument role = await roles.Find(tx, identity)
                    .Project(Builders<BsonDocument>.Projection.Include("PendingAdmission.Id").Include("MapMembership")).FirstOrDefaultAsync();
            if (role == null) return false;
            bool member = lease != 0 && role["MapMembership"].ToInt64() == lease;
            bool pending = role.TryGetValue("PendingAdmission", out var value) && value.IsBsonDocument &&
                    value.AsBsonDocument.GetValue("Id", 0L).ToInt64() == allocation;
            if (pending) identity.Add("PendingAdmission.Id", allocation);
            else
            {
                var granted = new BsonDocument { { "_id", allocation }, { "Player", player }, { "Token", token }, { "Granted", true } };
                if (!member || await roles.Database.GetCollection<BsonDocument>("MapAllocation").Find(tx, granted)
                            .Project(Builders<BsonDocument>.Projection.Include("_id")).FirstOrDefaultAsync() == null)
                    throw new RpcException(ErrorCode.ERR_Cancel, "Admission was superseded.");
                identity["MapMembership"] = lease;
            }
            if ((await roles.UpdateOneAsync(tx, identity, new BsonDocument("$inc", new BsonDocument("RosterRevision", 1L)))).MatchedCount != 1)
                throw new RpcException(ErrorCode.ERR_Cancel, "Role admission changed.");
            return member;
        }
        private static async ETTask Change(Scene root, BsonDocument filter, BsonDocument update)
        {
            await Commit(root, async (rows, tx) =>
            {
                UpdateResult result = await rows.UpdateOneAsync(tx, filter, update);
                if (result.MatchedCount != 1) throw new RpcException(ErrorCode.ERR_Cancel, "Map placement changed.");
            });
        }

        public static async ETTask<bool> MarkReady(Scene root, string map, long id, long token, long fiberId, long leaseId, bool accepting, long allocation, long player)
        {
            var filter = new BsonDocument { { "_id", Key(map, id) }, { "Token", token }, { "Closing", false },
                    { "Fiber", new BsonDocument("$in", new BsonArray { 0L, fiberId }) } };
            bool admitted = false;
            var roles = MapRoleProgressStore.Collection(root);
            await Commit(root, async (rows, tx) =>
            {
                // An unsuccessful attempt still remembers the lease ID so the sweeper
                // can retire the placement after a lost reply or allocator restart.
                // On remote hosts a map's stored Until is capped at the host's confirmed Until.
                admitted = accepting && leaseId != 0 && await MapInstanceLeaseHelper.TouchForAdmission(rows.Database, tx, leaseId);
                var fields = new BsonDocument("MapLease", leaseId);
                if (admitted) fields.Add("Fiber", fiberId);
                UpdateResult result = await rows.UpdateOneAsync(tx, filter, new BsonDocument("$set", fields));
                if (result.MatchedCount != 1) throw new RpcException(ErrorCode.ERR_Cancel, "Map placement changed.");
                if (admitted && allocation != 0)
                {
                    await TouchAdmission(roles, tx, allocation, player, token, leaseId);
                    var operation = new BsonDocument("_id", allocation).Add("Token", token);
                    if ((await rows.Database.GetCollection<BsonDocument>("MapAllocation").UpdateOneAsync(tx, operation,
                                new BsonDocument("$set", new BsonDocument("Granted", true)))).MatchedCount != 1)
                        throw new RpcException(ErrorCode.ERR_Cancel, "Map allocation was superseded.");
                }
            });
            return admitted;
        }
        public static async ETTask ChangeMember(MapCopy copy, long player, string action)
        {
            if (copy.CreationId == 0) return;
            var filter = new BsonDocument { { "Token", copy.CreationId }, { "Closing", false } };
            BsonDocument update;
            switch (action)
            {
                case "enter":
                    filter.Add("$or", new BsonArray { new BsonDocument("Waiting", player), new BsonDocument("Players", player) });
                    update = new BsonDocument { { "$pull", new BsonDocument("Waiting", player) }, { "$addToSet", new BsonDocument("Players", player) } };
                    break;
                case "leave":
                    update = new BsonDocument("$pull", new BsonDocument { { "Players", player }, { "Waiting", player } });
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(action));
            }
            if (action == "enter")
            {
                long leaseId = copy.MapLease;
                await Commit(copy.Root(), async (rows, tx) =>
                {
                    if (leaseId == 0 || !await MapInstanceLeaseHelper.TouchForAdmission(rows.Database, tx, leaseId))
                        throw new RpcException(ErrorCode.ERR_Cancel, "Map lease changed before entry acknowledgement.");
                    UpdateResult changed = await rows.UpdateOneAsync(tx, filter, update);
                    if (changed.MatchedCount != 1) throw new RpcException(ErrorCode.ERR_Cancel, "Map entry no longer reserved.");
                });
                return;
            }
            await Change(copy.Root(), filter, update);
        }

        public static async ETTask<(bool Closed, bool Absent)> CloseIfEmpty(Scene root, string name, long mapId, long token, long lease)
        {
            var roles = MapRoleProgressStore.Collection(root);
            bool closed = false, absent = false;
            await Commit(root, async (rows, tx) =>
            {
                closed = false;
                absent = false;
                if (lease != 0 && await roles.Find(tx, new BsonDocument("MapMembership", lease))
                            .Project(Builders<BsonDocument>.Projection.Include("RoleId").Exclude("_id")).FirstOrDefaultAsync() != null) return;
                var empty = new BsonDocument { { "_id", Key(name, mapId) }, { "Token", token }, { "Closing", false },
                        { "Waiting", new BsonDocument("$size", 0) }, { "Players", new BsonDocument("$size", 0) } };
                closed = (await rows.UpdateOneAsync(tx, empty, new BsonDocument("$set", new BsonDocument("Closing", true)))).MatchedCount == 1;
                if (!closed)
                    absent = await rows.Find(tx, new BsonDocument("Token", token)).Project(Builders<BsonDocument>.Projection.Include("_id"))
                            .FirstOrDefaultAsync() == null;
            });
            return (closed, absent);
        }

        public static async ETTask MarkClosing(Scene root, string map, long id, long token)
        {
            var filter = new BsonDocument { { "_id", Key(map, id) }, { "Token", token } };
            await Change(root, filter, new BsonDocument("$set", new BsonDocument("Closing", true)));
        }

        public static async ETTask Forget(Scene root, string map, long id, long token)
        {
            var filter = new BsonDocument { { "_id", Key(map, id) }, { "Token", token }, { "Closing", true } };
            await Commit(root, async (rows, tx) =>
            {
                if ((await rows.DeleteOneAsync(tx, filter)).DeletedCount != 1) return;
                // Only ungranted intents may be assigned another instance. Confirmed results keep their original token.
                var ungranted = new BsonDocument("Token", token).Add("Granted", new BsonDocument("$ne", true));
                await rows.Database.GetCollection<BsonDocument>("MapAllocation").UpdateManyAsync(tx, ungranted,
                        new BsonDocument("$set", new BsonDocument("MapId", 0L).Add("Token", 0L)));
            });
        }

        public static async ETTask Restore(MapManagerComponent manager)
        {
            EntityRef<MapManagerComponent> managerRef = manager;
            IMongoCollection<BsonDocument> rows = Rows(Database(manager.Root()), "MapPlacement");
            await rows.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(
                    Builders<BsonDocument>.IndexKeys.Ascending("Token"), new CreateIndexOptions { Unique = true }));
            List<BsonDocument> existing = await rows.Find(Builders<BsonDocument>.Filter.Empty).ToListAsync();
            manager = managerRef;
            foreach (var oldInfo in manager.MapInfos.Values) oldInfo.Dispose();
            manager.MapInfos.Clear();
            foreach (BsonDocument row in existing)
            {
                string name = row["_id"]["Map"].AsString;
                long id = row["_id"]["Id"].AsInt64;
                MapInfo info = manager.GetOrCreateInfo(name);
                long fiber = row["Fiber"].AsInt64;
                MapCopy copy = info.AddChildWithId<MapCopy, long>(id, fiber);
                var address = new Address(row["IP"].AsString, row["Port"].AsInt32);
                copy.HostActor = new ActorId(address, new FiberInstanceId(row["HostFiber"].AsInt64, row["HostInstance"].AsInt64));
                copy.HostBoot = row["Boot"].AsString;
                copy.HostName = row["HostName"].AsString;
                copy.CreationId = row["Token"].AsInt64;
                copy.MapLease = row.GetValue("MapLease", 0L).ToInt64();
                copy.MapActor = fiber == 0 ? default : new ActorId(address, new FiberInstanceId(fiber));
                copy.Restored = !row.Contains("Players") || !row.Contains("Waiting");
                foreach (var player in row.GetValue("Waiting", new BsonArray()).AsBsonArray) copy.AddWaitPlayer(player.AsInt64);
                foreach (var player in row.GetValue("Players", new BsonArray()).AsBsonArray) copy.Players.Add(player.AsInt64);
                if (row["Closing"].AsBoolean)
                {
                    copy.Status = MapCopyStatus.WaitFinish;

                }
            }
        }
    }
}