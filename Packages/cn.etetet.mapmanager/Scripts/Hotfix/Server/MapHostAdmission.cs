using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;

namespace ET.Server
{
    public static class MapHostAdmission
    {
        public static long LeaseDeadline() => Stopwatch.GetTimestamp() + (Stopwatch.Frequency * MapManagerComponent.LeaseMs / 1000);

        public static string ParseTypes(string config)
        {
            if (config == null) return string.Join(",", Enum.GetNames(typeof(CopyType)));
            var types = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string entry in config.Split(','))
            {
                string name = entry.Trim();
                if (!Enum.TryParse(name, true, out CopyType type) || !Enum.IsDefined(typeof(CopyType), type) ||
                    !string.Equals(type.ToString(), name, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Invalid ET_MAP_HOST_TYPES: " + entry);
                types.Add(type.ToString());
            }
            return string.Join(",", types);
        }

        public static bool Supports(string types, CopyType type) => Array.IndexOf(types.Split(','), type.ToString()) >= 0;

        public static int CurrentLimit(MapHostComponent host)
        {
            return Stopwatch.GetTimestamp() < host.LeaseDeadline ? CurrentLimit(host.DrainFile, host.CapacityFile, host.Slots) : 0;
        }

        public static bool LocalProcessDraining()
        {
            if (Environment.GetEnvironmentVariable("ET_MAP_ROLE") != "host") return false;
            return CurrentLimit(NodeMaintenance.Marker("ET_MAP_HOST_DRAIN_FILE"),
                    Environment.GetEnvironmentVariable("ET_MAP_HOST_SLOTS_FILE"), 1) == 0;
        }

        private static int CurrentLimit(string marker, string capacity, int slots)
        {
            if (!string.IsNullOrEmpty(marker) && File.Exists(marker)) return 0;
            if (string.IsNullOrEmpty(capacity)) return slots;
            try
            {
                return int.TryParse(File.ReadAllText(capacity), out int limit) && limit >= 0 ? limit : 0;
            }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
        }

        public static StringKV Metadata(MapHostComponent host, int limit, int used)
        {
            return new StringKV
            {
                { MapHostComponent.BootMetadata, host.Boot }, { MapHostComponent.SlotsMetadata, limit.ToString() },
                { MapHostComponent.UsedMetadata, used.ToString() }, { MapHostComponent.TypesMetadata, host.Types },
                { "MapHostPending", host.Creating.ToString() },
                { MapHostComponent.DrainingMetadata, File.Exists(host.DrainFile) ? "1" : "0" },
                { MapHostComponent.DrainedMetadata, File.Exists(host.DrainFile) && used == 0 && host.Creating == 0 ? "1" : "0" }
            };
        }

        public static async ETTask RenewLease(MapHostComponent host)
        {
            EntityRef<MapHostComponent> hostRef = host;
            while (true)
            {
                await host.Root().TimerComponent.WaitAsync(MapManagerComponent.LeaseMs / 4);
                host = hostRef;
                if (host == null || Stopwatch.GetTimestamp() >= host.LeaseDeadline) return;
                long deadline = LeaseDeadline();
                try
                {
                    long until = await MapPlacementStore.RenewHost(host.Root(), host.Boot);
                    host = hostRef;
                    if (host == null) return;
                    host.LeaseDeadline = until != 0 ? deadline : 0;
                    host.Fiber().GetSingleton<MapHostLeaseClock>().Publish(until, host.LeaseDeadline);
                }
                catch (Exception e)
                {
                    Log.Warning($"Map host renewal pending: {e.Message}");
                    host = hostRef;
                    if (host == null) return;
                }
            }
        }

        private static void PublishLocal(MapHostComponent host, bool confirmed)
        {
            int active = 0;
            foreach (long id in host.Fibers.Values) if (id != 0) ++active;
            bool drain = File.Exists(host.DrainFile);
            bool ready = Stopwatch.GetTimestamp() < host.LeaseDeadline || (drain && host.Creating == 0 && host.Fibers.Count == 0);
            int free = confirmed ? Math.Max(0, CurrentLimit(host) - host.Fibers.Count) : 0;
            NodeMaintenance.Publish("host", host.Root().Name, host.Boot, confirmed && ready, drain, free, active,
                    confirmed ? host.Creating : Math.Max(1, host.Creating), host.Types, host.Zone());
        }

        public static async ETTask Watch(MapHostComponent host, int lastLimit, int lastUsed)
        {
            EntityRef<MapHostComponent> hostRef = host;
            int lastCreating = -1;
            bool lastDrain = false;
            long confirmAgain = 0;
            while (true)
            {
                await host.Root().TimerComponent.WaitAsync(MapHostComponent.AdvertiseIntervalMs);
                host = hostRef;
                if (host == null) return;
                int limit = CurrentLimit(host), used = host.Fibers.Count, creating = host.Creating;
                bool drain = File.Exists(host.DrainFile);
                bool leaseValid = Stopwatch.GetTimestamp() < host.LeaseDeadline;
                if (!leaseValid && used > 0)
                {
                    foreach (long token in new List<long>(host.Fibers.Keys))
                    {
                        try
                        {
                            using var guard = await host.Root().CoroutineLockComponent.Wait(CoroutineLockType.MapHostCreation, token);
                            host = hostRef;
                            if (host == null) return;
                            if (!host.Fibers.TryGetValue(token, out long fiber) || fiber == 0 ||
                                await MapPlacementStore.StillAssigned(host.Root(), token, host.Boot)) continue;
                            host = hostRef;
                            if (host == null) return;
                            await host.Fiber().RemoveFiber(fiber);
                            host = hostRef;
                            if (host == null) return;
                            host.Fibers.Remove(token);
                        }
                        catch (Exception e) { Log.Warning($"Map host cleanup pending: {token} {e.Message}"); }
                        host = hostRef;
                        if (host == null) return;
                    }
                }
                limit = CurrentLimit(host);
                used = host.Fibers.Count;
                creating = host.Creating;
                drain = File.Exists(host.DrainFile);
                if (limit != lastLimit || used != lastUsed || creating != lastCreating || drain != lastDrain || Stopwatch.GetTimestamp() >= confirmAgain)
                {
                    PublishLocal(host, false);
                    try
                    {
                        await host.Root().GetComponent<ServiceDiscoveryProxy>().RegisterToServiceDiscovery(Metadata(host, limit, used));
                        lastLimit = limit;
                        lastUsed = used;
                        lastCreating = creating;
                        lastDrain = drain;
                        confirmAgain = Stopwatch.GetTimestamp() + Stopwatch.Frequency * MapManagerComponent.LeaseMs / 4000;
                    }
                    catch (Exception e)
                    {
                        Log.Warning($"Map host status update failed: {e.Message}");
                        lastLimit = -1;
                    }
                    host = hostRef;
                    if (host == null) return;
                }
                bool confirmed = lastLimit == CurrentLimit(host) && lastUsed == host.Fibers.Count &&
                        lastCreating == host.Creating && lastDrain == File.Exists(host.DrainFile);
                PublishLocal(host, confirmed);
            }
        }
    }
}