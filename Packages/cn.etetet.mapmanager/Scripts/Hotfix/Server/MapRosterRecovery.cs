using System;
using System.Collections.Generic;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Server
{
    public static class MapRosterRecovery
    {
        private static ProjectionDefinition<BsonDocument> Fields()
        {
            return Builders<BsonDocument>.Projection.Include("RoleId").Include("MapMembership")
                    .Include("PendingAdmission.Id").Include("Move.Id");
        }

        public static async ETTask<bool> Reconcile(MapCopy copy, long player, bool recover)
        {
            Scene root = copy.Root();
            if (root.GetComponent<DBManagerComponent>() == null) return false;
            EntityRef<MapCopy> copyRef = copy;
            EntityRef<Scene> rootRef = root;
            IMongoCollection<BsonDocument> roles = MapRoleProgressStore.Collection(root);
            var identity = new BsonDocument("RoleId", player);
            BsonDocument role = await roles.Find(identity).Project(Fields()).FirstOrDefaultAsync();
            if (role == null || !role.Contains("MapMembership")) return false;
            copy = copyRef;
            if (copy == null) return true;
            long memberLease = role["MapMembership"].ToInt64();
            bool member = copy.MapLease != 0 && copy.MapLease == memberLease;
            long admission = ReadId(role, "PendingAdmission");
            long move = ReadId(role, "Move");
            long token = copy.CreationId;
            bool waiting = false;
            if (admission != 0)
            {
                if (token == 0)
                {
                    waiting = copy.WaitAllocations.TryGetValue(player, out long localId) && localId == admission;
                }
                else
                {
                    var claim = new BsonDocument { { "_id", admission }, { "Player", player }, { "Token", token } };
                    var allocations = roles.Database.GetCollection<BsonDocument>("MapAllocation").WithReadConcern(ReadConcern.Majority);
                    waiting = await allocations.Find(claim).Project(Builders<BsonDocument>.Projection.Include("_id")).FirstOrDefaultAsync() != null;
                    copy = copyRef;
                    if (copy == null) return true;
                }
            }
            if (waiting && !member && copy.WaitEnterPlayer.ContainsKey(player))
            {
                // A restored reservation starts one grace period. A newer intent starts
                // a fresh one and its retries preserve the original deadline.
                copy.AddWaitPlayer(player, admission);
            }
            bool overdue = recover && waiting && copy.WaitEnterPlayer.TryGetValue(player, out long started) &&
                    copy.GetSingleton<TimeInfo>().ServerNow() - started >= MapManagerComponent.PendingGraceMs;
            if (overdue && move == admission)
            {
                // Location serializes resolution with target preparation and route publication.
                // An inconclusive RPC is an instruction to keep the reservation.
                var resolve = Map2Location_ResolveMove.Create();
                resolve.RoleId = player;
                resolve.MoveId = move;
                resolve.ReconcileAbandoned = true;
                var response = (Location2Map_ResolveMove)await copy.Root().GetComponent<LocationProxyComponent>().CallPrimaryWithRetry(player, resolve);
                if (response.Error != ErrorCode.ERR_Success) return true;
                root = rootRef;
                if (response.Committed && root != null)
                {
                    var release = M2M_ReleaseMoveSource.Create();
                    release.MoveId = move;
                    root.GetComponent<MessageSender>().Send(response.Source, release);
                    var activate = M2M_ActivateMove.Create();
                    activate.MoveId = move;
                    await root.GetComponent<MessageSender>().Call(response.Actor, activate, false);
                }
                copy = copyRef;
                return copy == null || await Reconcile(copy, player, false);
            }
            bool cancelUnstarted = overdue && move == 0;
            waiting = waiting && !member && !cancelUnstarted;
            if (!cancelUnstarted && member == copy.Players.Contains(player) && waiting == copy.WaitEnterPlayer.ContainsKey(player))
                return true;

            // A real write to the role races against a transfer beginning/finishing or a
            // second admission. Even after the grace period a live Move cannot be evicted.
            var guard = new BsonDocument { { "RoleId", player }, { "MapMembership", memberLease },
                    { "PendingAdmission.Id", admission == 0 ? new BsonDocument("$exists", false) : (BsonValue)admission },
                    { "Move.Id", move == 0 ? new BsonDocument("$exists", false) : (BsonValue)move } };
            var update = new BsonDocument("$inc", new BsonDocument("RosterRevision", 1L));
            if (cancelUnstarted) update.Add("$unset", new BsonDocument("PendingAdmission", 1));
            bool applied;
            if (token == 0)
            {
                applied = (await roles.UpdateOneAsync(guard, update)).MatchedCount == 1;
            }
            else
            {
                bool changed = false;
                root = rootRef;
                await MapPlacementStore.Commit(root, async (placements, tx) =>
                {
                    changed = (await roles.UpdateOneAsync(tx, guard, update)).MatchedCount == 1;
                    if (!changed) return;
                    var placement = new BsonDocument("Token", token).Add("Closing", false);
                    BsonDocument roster = member
                            ? new BsonDocument("$addToSet", new BsonDocument("Players", player)).Add("$pull", new BsonDocument("Waiting", player))
                            : waiting
                                    ? new BsonDocument("$addToSet", new BsonDocument("Waiting", player)).Add("$pull", new BsonDocument("Players", player))
                                    : new BsonDocument("$pull", new BsonDocument { { "Waiting", player }, { "Players", player } });
                    if ((await placements.UpdateOneAsync(tx, placement, roster)).MatchedCount != 1)
                        throw new RpcException(ErrorCode.ERR_Cancel, "Map roster changed.");
                });
                applied = changed;
            }
            copy = copyRef;
            if (copy == null || !applied) return true;
            if (member) copy.Players.Add(player); else copy.Players.Remove(player);
            if (waiting) copy.AddWaitPlayer(player, admission);
            else { copy.WaitEnterPlayer.Remove(player); copy.WaitAllocations.Remove(player); }
            return true;
        }

        private static long ReadId(BsonDocument role, string field)
        {
            return role.TryGetValue(field, out BsonValue sub) && sub.IsBsonDocument && sub.AsBsonDocument.TryGetValue("Id", out BsonValue id)
                    ? id.ToInt64() : 0;
        }

        public static async ETTask Notify(MapCopy copy, long player, bool entered)
        {
            EntityRef<MapCopy> copyRef = copy;
            if (!await Reconcile(copy, player, false))
            {
                copy = copyRef;
                if (copy == null) return;
                await MapPlacementStore.ChangeMember(copy, player, entered ? "enter" : "leave");
                copy = copyRef;
                if (copy == null) return;
                if (entered) copy.AddPlayer(player);
                else
                {
                    copy.Players.Remove(player);
                    copy.WaitEnterPlayer.Remove(player);
                    copy.WaitAllocations.Remove(player);
                }
            }
            copy = copyRef;
            if (!entered && copy != null) await RetireEmpty(copy);
        }

        public static async ETTask Sweep(MapCopy copy)
        {
            EntityRef<MapCopy> copyRef = copy;
            var differences = new HashSet<long>(copy.Players);
            if (copy.MapLease != 0)
            {
                var committed = await MapRoleProgressStore.Collection(copy.Root()).Find(new BsonDocument("MapMembership", copy.MapLease))
                        .Project(Builders<BsonDocument>.Projection.Include("RoleId").Exclude("_id")).ToListAsync();
                foreach (var row in committed)
                {
                    long player = row["RoleId"].ToInt64();
                    if (!differences.Remove(player)) differences.Add(player);
                }
            }
            copy = copyRef;
            if (copy == null) return;
            differences.UnionWith(copy.WaitEnterPlayer.Keys);
            foreach (long player in differences)
            {
                copy = copyRef;
                if (copy == null || copy.Status == MapCopyStatus.WaitFinish) return;
                try
                {
                    await Reconcile(copy, player, true);
                }
                catch (RpcException e) when (e.Error == ErrorCode.ERR_LocationGetRetry || e.Error == ErrorCode.ERR_Cancel)
                {
                    // The next sweep uses the new route or retries this exact intent.
                }
                catch (Exception e)
                {
                    Log.Warning($"Map membership recovery pending for role {player}: {e.Message}");
                }
            }
            copy = copyRef;
            if (copy != null) await RetireEmpty(copy);
        }

        // Called while holding the map-name lock. A late notification may never
        // override a committed member or a reservation that survived allocator restart.
        public static async ETTask RetireEmpty(MapCopy copy, bool merged = false)
        {
            if (copy.Restored || copy.Status != MapCopyStatus.Running || copy.WaitEnterPlayer.Count != 0 || copy.Players.Count != 0) return;
            if (!merged && copy.CreationId == 0 && copy.MapLease == 0) return;
            MapInfo info = copy.GetParent<MapInfo>();
            bool unpublished = copy.CreationId != 0 && copy.MapActor == default;
            if (!merged && !unpublished && !(copy.CreationId != 0 && MapPlacementHelper.IsHostDraining(copy)) &&
                    copy.Fiber().GetSingleton<MapConfigCategory>().GetByName(info.MapName).CopyType != CopyType.Copy) return;
            EntityRef<MapCopy> copyRef = copy;
            long id = copy.Id;
            if (copy.CreationId != 0)
            {
                (bool closed, bool absent) = await MapPlacementStore.CloseIfEmpty(copy.Root(), info.MapName, id, copy.CreationId, copy.MapLease);
                if (absent)
                {
                    copy = copyRef;
                    if (copy != null) copy.GetParent<MapInfo>().RemoveChild(id);
                }
                if (!closed) return;
            }
            else if (copy.MapLease != 0 && await MapRoleProgressStore.Collection(copy.Root()).Find(new BsonDocument("MapMembership", copy.MapLease))
                            .Project(Builders<BsonDocument>.Projection.Include("RoleId").Exclude("_id")).FirstOrDefaultAsync() != null) return;
            copy = copyRef;
            if (copy == null) return;
            copy.Status = MapCopyStatus.WaitFinish;
            copy.GetParent<MapInfo>().RetryRemoval(id).Coroutine();
        }
    }
}