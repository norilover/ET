using System;
using System.Collections.Generic;

namespace ET.Server
{
    public static class MapPlacementRetirement
    {
        // Caller owns the zone/map-name placement lock.
        public static async ETTask Retire(MapCopy copy)
        {
            if (copy.Status == MapCopyStatus.WaitFinish) return;
            long id = copy.Id;
            MapInfo info = copy.GetParent<MapInfo>();
            EntityRef<MapInfo> infoRef = info;
            EntityRef<MapCopy> copyRef = copy;
            if (copy.CreationId != 0)
            {
                await MapPlacementStore.MarkClosing(copy.Root(), info.MapName, id, copy.CreationId);
                copy = copyRef;
                info = infoRef;
                if (copy == null || info == null) return;
            }
            copy.Status = MapCopyStatus.WaitFinish;
            info.RetryRemoval(id).Coroutine();
        }

        public static async ETTask<bool> RetireIfExpired(MapCopy copy)
        {
            EntityRef<MapCopy> copyRef = copy;
            if (copy.MapLease == 0)
            {
                if (copy.CreationId == 0 || !await MapPlacementStore.RetiredHost(copy.Root(), copy.HostBoot)) return false;
            }
            else if (!await MapInstanceLeaseHelper.HasExpired(copy.Root(), copy.MapLease)) return false;
            copy = copyRef;
            if (copy != null) await Retire(copy);
            return true;
        }

        public static async ETTask Monitor(MapManagerComponent manager)
        {
            EntityRef<MapManagerComponent> managerRef = manager;
            while (true)
            {
                await manager.Root().TimerComponent.WaitAsync(MapInstanceLeaseComponent.LeaseMilliseconds / 2);
                manager = managerRef;
                if (manager == null) return;
                if (!manager.AcceptsWork()) continue;
                var known = new List<EntityRef<MapCopy>>();
                foreach (var infoRef in manager.MapInfos.Values)
                {
                    MapInfo info = infoRef;
                    foreach (Entity entity in info.Children.Values)
                    {
                        MapCopy copy = (MapCopy)entity;
                        if ((copy.MapLease != 0 || copy.CreationId != 0) && copy.Status != MapCopyStatus.WaitFinish) known.Add(copy);
                    }
                }
                foreach (var copyRef in known)
                {
                    manager = managerRef;
                    if (manager == null) return;
                    if (!manager.AcceptsWork()) break;
                    MapCopy copy = copyRef;
                    if (copy == null) continue;
                    string map = copy.GetParent<MapInfo>().MapName;
                    try
                    {
                        using var guard = await manager.Root().CoroutineLockComponent.Wait(CoroutineLockType.MapPlacement, map.GetLongHashCode());
                        copy = copyRef;
                        if (copy != null && !await RetireIfExpired(copy))
                        {
                            copy = copyRef;
                            if (copy != null) await MapRosterRecovery.Sweep(copy);
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Warning($"Map lease check pending: {map} {e.Message}");
                    }
                }
                manager = managerRef;
                if (manager == null) return;
            }
        }
    }
}