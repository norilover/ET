using System;
using System.Collections.Generic;

namespace ET.Server
{
    [EntitySystemOf(typeof(MapCopy))]
    public static partial class MapCopySystem
    {
        [EntitySystem]
        private static void Destroy(this MapCopy self)
        {
            if (self.CreationId == 0 && self.FiberId != 0) self.Fiber().RemoveFiber(self.FiberId).Coroutine();
        }

        [EntitySystem]
        private static void Awake(this MapCopy self, long fiberId)
        {
            self.FiberId = fiberId;
        }

        public static void AddPlayer(this MapCopy self, long playerId)
        {
            if (self.Players.Contains(playerId)) return;
            if (!self.WaitEnterPlayer.Remove(playerId) && !self.Restored)
                throw new InvalidOperationException($"Player not reserved on map: {playerId}");
            self.WaitAllocations.Remove(playerId);
            self.Players.Add(playerId);
        }

        public static void AddWaitPlayer(this MapCopy self, long playerId, long allocation = 0)
        {
            if (self.Players.Contains(playerId)) return;
            if (!self.WaitEnterPlayer.ContainsKey(playerId) ||
                (allocation != 0 && self.WaitAllocations.TryGetValue(playerId, out long previous) && previous != allocation))
                self.WaitEnterPlayer[playerId] = self.GetSingleton<TimeInfo>().ServerNow();
            if (allocation != 0) self.WaitAllocations[playerId] = allocation;
        }
    }

    [EntitySystemOf(typeof(MapInfo))]
    public static partial class MapInfoSystem
    {
        [EntitySystem]
        private static void Awake(this MapInfo self, string mapName)
        {
            self.MapName = mapName;
        }

        private static long GetNotUsedLineNumber(this MapInfo self)
        {
            long line = 1;
            while (self.GetChild<MapCopy>(line) != null) ++line;
            return line;
        }

        public static async ETTask RemoveCopy(this MapInfo self, long id)
        {
            EntityRef<MapInfo> infoRef = self;
            using var guard = await self.Root().CoroutineLockComponent.Wait(CoroutineLockType.MapPlacement, self.MapName.GetLongHashCode());
            self = infoRef;
            MapCopy copy = self?.GetChild<MapCopy>(id);
            if (copy == null) return;
            EntityRef<MapCopy> copyRef = copy;
            copy.Status = MapCopyStatus.WaitFinish;
            if (copy.CreationId == 0)
            {
                long fiberId = copy.FiberId;
                copy.FiberId = 0;
                await self.Fiber().RemoveFiber(fiberId);
            }
            else
            {
                string name = self.MapName;
                long token = copy.CreationId;
                await MapPlacementStore.MarkClosing(self.Root(), name, id, token);
                copy = copyRef;
                bool retired = await MapPlacementStore.RetiredHost(copy.Root(), copy.HostBoot);
                copy = copyRef;
                if (!retired)
                {
                    MapHost_RemoveRequest remove = MapHost_RemoveRequest.Create();
                    remove.CreationId = token;
                    remove.HostBoot = copy.HostBoot;
                    var removed = (MapHost_RemoveResponse)await copy.Root().GetComponent<MessageSender>().Call(copy.HostActor, remove);
                    if (removed.Error != ErrorCode.ERR_Success) throw new RpcException(removed.Error, removed.Message);
                }
                self = infoRef;
                await MapPlacementStore.Forget(self.Root(), name, id, token);
            }
            self = infoRef;
            self?.RemoveChild(id);
        }

        public static async ETTask RetryRemoval(this MapInfo self, long id)
        {
            EntityRef<MapInfo> infoRef = self;
            while (true)
            {
                try
                {
                    await self.RemoveCopy(id);
                    return;
                }
                catch (Exception e)
                {
                    Log.Warning($"Map removal pending: {id}, {e.Message}");
                }
                self = infoRef;
                if (self == null || !self.GetParent<MapManagerComponent>().AcceptsWork()) return;
                await self.Root().TimerComponent.WaitAsync(MapManagerComponent.RemovalRetryMs);
                self = infoRef;
                if (self == null) return;
            }
        }

        public static async ETTask<MapCopy> GetCopy(this MapInfo self, long id = 0)
        {
            return await self.GetParent<MapManagerComponent>().GetMapAsync(self.MapName, id);
        }

        public static MapCopy SelectCopy(this MapInfo self, long id, long playerId)
        {
            MapConfig config = self.Fiber().GetSingleton<MapConfigCategory>().GetByName(self.MapName);
            if (id != 0)
            {
                MapCopy existing = self.GetChild<MapCopy>(id);
                if (existing == null || existing.Status == MapCopyStatus.WaitFinish || !MapPlacementHelper.IsAvailable(existing)) return null;
                return existing;
            }

            foreach (var kv in self.Children)
            {
                MapCopy copy = (MapCopy)kv.Value;
                if (playerId != 0 && (copy.Players.Contains(playerId) || copy.WaitEnterPlayer.ContainsKey(playerId)))
                {
                    if (copy.Status == MapCopyStatus.WaitFinish) continue;
                    if (!MapPlacementHelper.IsAvailable(copy)) return null;
                    return copy;
                }
            }
            foreach (var kv in self.Children)
            {
                MapCopy copy = (MapCopy)kv.Value;
                if (copy.Status != MapCopyStatus.Running || copy.Restored || !MapPlacementHelper.IsAvailable(copy, false)) continue;
                if (copy.Players.Count + copy.WaitEnterPlayer.Count < config.RecommendPlayerNum)
                    return copy;
            }

            long mapId = config.CopyType == CopyType.Line ? self.GetNotUsedLineNumber() : IdGenerater.Instance.GenerateId();
            MapManagerComponent manager = self.GetParent<MapManagerComponent>();
            ServiceInfo host = manager.RemoteAllocation ? MapPlacementHelper.SelectHost(manager, config.CopyType) : null;
            if (manager.RemoteAllocation && host == null)
                throw new RpcException(ErrorCode.ERR_NotFoundActor, "No map host with available capacity.");

            MapCopy created = self.AddChildWithId<MapCopy, long>(mapId, 0);
            if (host != null)
            {
                created.CreationId = IdGenerater.Instance.GenerateId();
                created.HostActor = host.ActorId;
                created.HostName = host.SceneName;
                created.HostBoot = host.Metadata[MapHostComponent.BootMetadata];
            }
            return created;
        }
    }

    [EntitySystemOf(typeof(MapManagerComponent))]
    public static partial class MapManagerComponentSystem
    {
        [EntitySystem]
        private static void Awake(this MapManagerComponent self)
        {
        }

        public static MapInfo GetOrCreateInfo(this MapManagerComponent self, string mapName)
        {
            if (self.MapInfos.TryGetValue(mapName, out var previous)) return previous;
            MapConfig mapConfig = self.Fiber().GetSingleton<MapConfigCategory>().GetByName(mapName);
            MapInfo info = self.AddChild<MapInfo, string>(mapName);
            if (mapConfig.CopyType == CopyType.Line) info.AddComponent<MergeLinesComponent>();
            self.MapInfos.Add(mapName, info);
            return info;
        }

        public static async ETTask<MapCopy> GetMapAsync(this MapManagerComponent self, string mapName, long id = 0, long playerId = 0, long allocationId = 0)
        {
            EntityRef<MapManagerComponent> managerRef = self;
            using var guard = await self.Root().CoroutineLockComponent.Wait(CoroutineLockType.MapPlacement, mapName.GetLongHashCode());
            self = managerRef;
            long targetId = id;
            long expectedToken = 0;
            bool granted = false;
            if (self.RemoteAllocation && allocationId != 0)
            {
                (long assigned, long token, bool previousGrant) = await MapPlacementStore.Lookup(self.Root(), allocationId, mapName, id, playerId);
                if (assigned != 0) { targetId = assigned; expectedToken = token; granted = previousGrant; }
                self = managerRef;
            }
            MapInfo info = self.GetOrCreateInfo(mapName);
            EntityRef<MapInfo> infoRef = info;
            MapCopy copy;
            while (true)
            {
                copy = expectedToken == 0 ? info.SelectCopy(targetId, playerId) : info.GetChild<MapCopy>(targetId);
                if (copy != null && copy.Status == MapCopyStatus.WaitFinish) return null;
                if (copy == null || (expectedToken != 0 && copy.CreationId != expectedToken)) return null;
                EntityRef<MapCopy> candidateRef = copy;
                bool retired = await MapPlacementRetirement.RetireIfExpired(copy);
                copy = candidateRef;
                self = managerRef;
                info = infoRef;
                if (self == null || info == null || copy == null) throw new RpcException(ErrorCode.ERR_Cancel, "Allocator changed.");
                if (!retired) break;
                if (targetId != 0) return null;
            }
            EntityRef<MapCopy> copyRef = copy;
            if (playerId != 0 && copy.MapLease != 0 && !granted)
            {
                await MapRosterRecovery.Reconcile(copy, playerId, false);
                copy = copyRef;
                self = managerRef;
                if (copy == null || self == null) throw new RpcException(ErrorCode.ERR_Cancel, "Allocator changed.");
            }
            bool resume = granted || copy.Players.Contains(playerId);
            if (!resume && MapPlacementHelper.IsHostDraining(copy))
            {
                await MapPlacementStore.ReleaseUngrant(copy, allocationId, playerId);
                throw new RpcException(ErrorCode.ERR_Cancel, "Map host is draining.");
            }
            if (self.RemoteAllocation)
            {
                await MapPlacementStore.Reserve(self.Root(), mapName, copy, allocationId, id, playerId);
                copy = copyRef;
                if (copy == null) throw new RpcException(ErrorCode.ERR_Cancel, "Placement view changed.");
            }
            if (playerId != 0) copy.AddWaitPlayer(playerId, allocationId);
            return await MapPlacementHelper.Prepare(copy, allocationId, playerId, resume);
        }
        public static MapCopy GetMap(this MapManagerComponent self, string mapName, long mapId)
        {
            if (!self.MapInfos.TryGetValue(mapName, out EntityRef<MapInfo> infoRef)) return null;
            MapInfo info = infoRef;
            return info.GetChild<MapCopy>(mapId);
        }
    }
}