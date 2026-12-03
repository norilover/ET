using System;
using System.Diagnostics;
using System.IO;

namespace ET.Server
{
    public static class MapAllocatorLeadership
    {
        public static bool AcceptsWork(this MapManagerComponent manager)
        {
            return !manager.RemoteAllocation || (manager.Ready && Stopwatch.GetTimestamp() < manager.Deadline);
        }

        public static StringKV Metadata(long epoch)
        {
            return new StringKV { { MapAllocatorRoute.ActiveKey, epoch > 0 ? "1" : "0" }, { MapAllocatorRoute.EpochKey, epoch.ToString() } };
        }

        private static string Replacement(MapManagerComponent manager)
        {
            string selected = null;
            foreach (ServiceInfo peer in manager.Root().GetComponent<ServiceDiscoveryProxy>().GetBySceneTypeAndZone(SceneType.MapManager, manager.Zone()))
            {
                if (!peer.Metadata.TryGetValue("MapAllocatorBoot", out string boot) || boot == manager.Boot ||
                    !peer.Metadata.TryGetValue("MapAllocatorCandidate", out string candidate) || candidate != "1") continue;
                if (selected == null || string.CompareOrdinal(boot, selected) < 0) selected = boot;
            }
            return selected;
        }

        private static bool PublishedPrimary(MapManagerComponent manager, string boot, long epoch)
        {
            if (boot == null || epoch <= 0 || boot == manager.Boot) return false;
            foreach (ServiceInfo peer in manager.Root().GetComponent<ServiceDiscoveryProxy>().GetBySceneTypeAndZone(SceneType.MapManager, manager.Zone()))
            {
                if (peer.Metadata.TryGetValue("MapAllocatorBoot", out string other) && other == boot &&
                    peer.Metadata.TryGetValue(MapAllocatorRoute.ActiveKey, out string active) && active == "1" &&
                    peer.Metadata.TryGetValue("MapAllocatorDraining", out string drain) && drain == "0" &&
                    peer.Metadata.TryGetValue(MapAllocatorRoute.EpochKey, out string value) && long.TryParse(value, out long term) && epoch == term)
                    return true;
            }
            return false;
        }

        private static void ResumeClosures(MapManagerComponent manager)
        {
            foreach (var infoRef in manager.MapInfos.Values)
            {
                MapInfo info = infoRef;
                foreach (Entity entity in info.Children.Values)
                {
                    var copy = (MapCopy)entity;
                    if (copy.Status == MapCopyStatus.WaitFinish) info.RetryRemoval(copy.Id).Coroutine();
                }
            }
        }

        private static async ETTask RenewWhileRestoring(MapManagerComponent manager, long epoch)
        {
            EntityRef<MapManagerComponent> managerRef = manager;
            while (true)
            {
                await manager.Root().TimerComponent.WaitAsync(MapManagerComponent.LeaseMs / 4);
                manager = managerRef;
                if (manager == null || manager.RestoringEpoch != epoch) return;
                long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * MapManagerComponent.LeaseMs / 1000;
                try
                {
                    if (!await MapPlacementStore.MaintainOrHandOff(manager.Root(), manager.Boot, epoch, null)) return;
                    manager = managerRef;
                    if (manager == null || manager.RestoringEpoch != epoch) return;
                    manager.Deadline = deadline;
                }
                catch (Exception e)
                {
                    Log.Warning($"Allocator restore renewal pending: {e.Message}");
                    manager = managerRef;
                    if (manager == null) return;
                }
            }
        }

        public static async ETTask RunElection(this MapManagerComponent manager)
        {
            EntityRef<MapManagerComponent> managerRef = manager;
            string published = null;
            long restored = 0, resumed = 0;
            while (true)
            {
                manager = managerRef;
                if (manager == null) return;
                bool drain = File.Exists(manager.DrainFile);
                bool drained = false, healthy = false, owned = false;
                long epoch = 0;
                try
                {
                    long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * MapManagerComponent.LeaseMs / 1000;
                    if (drain)
                    {
                        (string owner, long term) = await MapPlacementStore.CurrentLeader(manager.Root());
                        manager = managerRef;
                        if (manager == null) return;
                        if (owner == manager.Boot)
                        {
                            owned = true;
                            string target = Replacement(manager);
                            manager.HandoffPending = target != null;
                            if (manager.Requests != 0) target = null;
                            bool committed = await MapPlacementStore.MaintainOrHandOff(manager.Root(), owner, term, target);
                            if (committed && target == null) epoch = term;
                            if (committed && target != null) owned = false;
                        }
                        else
                        {
                            manager.HandoffPending = true;
                            drained = manager.Requests == 0 && PublishedPrimary(manager, owner, term);
                        }
                    }
                    else
                    {
                        manager.HandoffPending = false;
                        epoch = await MapPlacementStore.AcquireOrRenew(manager.Root(), manager.Boot);
                        owned = epoch != 0;
                    }
                    manager = managerRef;
                    if (manager == null) return;
                    manager.Epoch = epoch;
                    manager.Deadline = deadline;
                    if (epoch != restored)
                    {
                        manager.Ready = false;
                        if (epoch != 0)
                        {
                            manager.RestoringEpoch = epoch;
                            RenewWhileRestoring(manager, epoch).Coroutine();
                            try
                            {
                                await MapPlacementStore.Restore(manager);
                                manager = managerRef;
                                if (manager == null) return;
                                deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * MapManagerComponent.LeaseMs / 1000;
                                bool stillOwner = await MapPlacementStore.MaintainOrHandOff(manager.Root(), manager.Boot, epoch, null);
                                manager = managerRef;
                                if (manager == null) return;
                                manager.Deadline = stillOwner ? deadline : 0;
                                manager.Ready = stillOwner && Stopwatch.GetTimestamp() < deadline;
                            }
                            finally
                            {
                                manager = managerRef;
                                if (manager != null) manager.RestoringEpoch = 0;
                            }
                        }
                        restored = manager.Ready ? epoch : 0;
                    }
                    else manager.Ready = epoch > 0 && Stopwatch.GetTimestamp() < deadline;
                    healthy = true;
                }
                catch (Exception e)
                {
                    manager = managerRef;
                    if (manager == null) return;
                    manager.Ready = false;
                    Log.Warning($"Map allocator election: {e.Message}");
                }
                long active = manager.AcceptsWork() && !manager.HandoffPending ? epoch : 0;
                if (active != resumed)
                {
                    if (active != 0) ResumeClosures(manager);
                    resumed = active;
                }
                bool candidate = healthy && !drain;
                var metadata = Metadata(active);
                metadata.Add("MapAllocatorBoot", manager.Boot);
                metadata.Add("MapAllocatorCandidate", candidate ? "1" : "0");
                metadata.Add("MapAllocatorDraining", drain ? "1" : "0");
                metadata.Add("MapAllocatorDrained", drained ? "1" : "0");
                string state = $"{active}/{candidate}/{drain}/{drained}";
                if (state != published)
                {
                    try
                    {
                        await manager.Root().GetComponent<ServiceDiscoveryProxy>().RegisterToServiceDiscovery(metadata);
                        published = state;
                    }
                    catch (Exception e)
                    {
                        published = null;
                        Log.Warning($"Map allocator advertisement: {e.Message}");
                    }
                    manager = managerRef;
                    if (manager == null) return;
                }
                NodeMaintenance.Publish("allocator", manager.Root().Name, manager.Boot, published == state && (candidate || drained), drain,
                        candidate ? 1 : 0, Math.Max(manager.Requests, owned ? 1 : 0), drain && !drained ? 1 : manager.Requests, "", manager.Zone());
                await manager.Root().TimerComponent.WaitAsync(MapManagerComponent.LeaseMs / 4);
            }
        }
    }
}
