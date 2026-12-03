using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace ET.Server
{
    [FriendOf(typeof(PlayerComponent))]
    [FriendOf(typeof(GateSessionKeyComponent))]
    public static class GateAdmission
    {
        public static GateAdmissionRequest Track(GateSessionKeyComponent tickets, bool reservation = false)
        {
            return new GateAdmissionRequest(tickets, reservation);
        }

        public static void Configure(GateSessionKeyComponent self)
        {
            self.DrainFile = NodeMaintenance.Marker("ET_GATE_DRAIN_FILE");
            string capacity = Environment.GetEnvironmentVariable("ET_GATE_CAPACITY");
            if (capacity == null && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ET_MAINTENANCE_DIR")))
                throw new ArgumentException("ET_GATE_CAPACITY is required for a managed Gate");
            if (capacity != null && (!int.TryParse(capacity, out self.Capacity) || self.Capacity <= 0 || self.Capacity == int.MaxValue))
                throw new ArgumentException("ET_GATE_CAPACITY must be between 1 and 2147483646");
            self.IsDraining = IsDrainRequested(self);
        }

        public static bool IsDrainRequested(GateSessionKeyComponent self)
        {
            return !string.IsNullOrEmpty(self.DrainFile) && File.Exists(self.DrainFile);
        }

        private static bool HasRoute(GateSessionKeyComponent self) => Stopwatch.GetTimestamp() < self.RouteValidUntil;

        // 单独探测，慢 RPC 不阻塞排空心跳。截止时刻取自发起请求时，迟到的响应不能延长就绪。
        public static async ETTask WatchLocation(Scene root)
        {
            EntityRef<Scene> rootRef = root;
            while (root != null)
            {
                long until = 0;
                var candidates = root.GetComponent<ServiceDiscoveryProxy>().GetBySceneTypeAndZone(SceneType.Location, root.Zone());
                if (candidates.Count > 0)
                {
                    try
                    {
                        var primary = LocationPrimaryHelper.SelectStablePrimaryServiceInfo(candidates);
                        long started = Stopwatch.GetTimestamp();
                        var probe = ObjectGetRequest.Create();
                        probe.Type = LocationType.Unit;
                        probe.Key = root.Id;
                        IResponse reply = await root.GetComponent<MessageSender>().Call(primary.ActorId, probe, GateSessionKeyComponent.RouteProbeMs, false);
                        if (reply.Error == ErrorCode.ERR_Success)
                            until = started + Stopwatch.Frequency * GateSessionKeyComponent.RouteFreshMs / 1000;
                    }
                    catch (Exception e)
                    {
                        Log.Debug($"gate location probe failed: {e.Message}");
                    }
                }
                root = rootRef;
                if (root == null) return;
                root.GetComponent<GateSessionKeyComponent>().RouteValidUntil = until;
                await root.TimerComponent.WaitAsync(GateSessionKeyComponent.RouteProbeMs);
                root = rootRef;
            }
        }

        private static int LivePlayers(Scene scene)
        {
            int count = 0;
            foreach (EntityRef<Player> playerRef in scene.GetComponent<PlayerComponent>().dictionary.Values)
            {
                Player player = playerRef;
                if (player?.GetComponent<PlayerSessionComponent>()?.Session != null) ++count;
            }
            return count;
        }

        private static int FreeSlots(GateSessionKeyComponent tickets, int sessions)
        {
            return Math.Max(0, tickets.Capacity - sessions - tickets.sessionKey.Count - tickets.PendingReservations);
        }

        // 所有显式申报的可用节点分值为正；旧节点的零分仅用作回退。
        public static bool TryGetNewLoginCapacity(StringKV metadata, out int free)
        {
            free = 0;
            if (metadata.TryGetValue(GateSessionKeyComponent.DrainingMetadata, out string draining) && draining == "1") return false;
            return !metadata.TryGetValue(GateSessionKeyComponent.FreeMetadata, out string raw) ||
                    (int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out free) && free > 0);
        }

        public static bool CanReserve(Scene scene, string account)
        {
            GateSessionKeyComponent tickets = scene.GetComponent<GateSessionKeyComponent>();
            if (!HasRoute(tickets)) return false;
            if (scene.GetComponent<PlayerComponent>().GetByAccount(account)?.GetComponent<PlayerSessionComponent>()?.Session != null ||
                    tickets.sessionKey.ContainsValue(account)) return true;
            if (tickets.IsDraining || IsDrainRequested(tickets)) return false;
            return (long)LivePlayers(scene) + tickets.sessionKey.Count + tickets.PendingReservations <= tickets.Capacity;
        }

        private static int Outstanding(Scene root, GateSessionKeyComponent self, int sessions)
        {
            int local = self.PendingRequests + self.sessionKey.Count;
            // 内存已空但还没有多数派确认时留一个阻塞项。启动标识可区分重启前的旧租约。
            if (self.IsDraining && sessions == 0 && local == 0 && root.GetComponent<DBManagerComponent>() != null &&
                self.OwnershipRevision != self.EmptyRevision) return 1;
            return local;
        }

        public static StringKV Metadata(Scene root, string endpoint)
        {
            GateSessionKeyComponent self = root.GetComponent<GateSessionKeyComponent>();
            int sessions = LivePlayers(root);
            var metadata = new StringKV
            {
                { ServiceMetaKey.InnerIPOuterPort, endpoint },
                { GateSessionKeyComponent.ReadyMetadata, HasRoute(self) ? "1" : "0" },
                { GateSessionKeyComponent.DrainingMetadata, self.IsDraining ? "1" : "0" }
            };
            if (self.Capacity != int.MaxValue)
                metadata.Add(GateSessionKeyComponent.FreeMetadata, FreeSlots(self, sessions).ToString(CultureInfo.InvariantCulture));
            if (self.IsDraining)
            {
                metadata.Add("GateSessions", sessions.ToString(CultureInfo.InvariantCulture));
                metadata.Add("GateTickets", self.sessionKey.Count.ToString(CultureInfo.InvariantCulture));
                metadata.Add("GatePending", self.PendingRequests.ToString(CultureInfo.InvariantCulture));
                int outstanding = Outstanding(root, self, sessions);
                metadata.Add("GateOwnershipPending", (outstanding - self.sessionKey.Count - self.PendingRequests).ToString(CultureInfo.InvariantCulture));
                metadata.Add("GateDrained", sessions == 0 && outstanding == 0 ? "1" : "0");
            }
            return metadata;
        }

        public static async ETTask Monitor(Scene root, string endpoint)
        {
            EntityRef<Scene> rootRef = root;
            string lastPublished = null;
            bool registeredReady = false;
            bool registeredDrain = false;
            while (root != null)
            {
                GateSessionKeyComponent self = root.GetComponent<GateSessionKeyComponent>();
                bool draining = IsDrainRequested(self);
                if (draining != self.IsDraining) self.EmptyRevision = -1;
                self.IsDraining = draining;
                int sessions = LivePlayers(root);
                if (self.IsDraining && sessions == 0 && self.PendingRequests == 0 && self.sessionKey.Count == 0 &&
                    self.EmptyRevision != self.OwnershipRevision && root.GetComponent<DBManagerComponent>() != null)
                {
                    long revision = self.OwnershipRevision;
                    try
                    {
                        bool occupied = await GateSessionOwnership.HasLiveOwner(root, self.BootId);
                        root = rootRef;
                        if (root == null) return;
                        self = root.GetComponent<GateSessionKeyComponent>();
                        if (!occupied && self.OwnershipRevision == revision) self.EmptyRevision = revision;
                    }
                    catch (Exception e)
                    {
                        Log.Warning($"gate drain ownership check pending: {e.Message}");
                    }
                    root = rootRef;
                    if (root == null) return;
                    self = root.GetComponent<GateSessionKeyComponent>();
                    sessions = LivePlayers(root);
                }
                int pending = Outstanding(root, self, sessions);
                bool ready = HasRoute(self);
                int free = FreeSlots(self, sessions);
                string state = $"{ready}/{self.IsDraining}/{(self.Capacity == int.MaxValue ? 0 : free)}";
                if (self.IsDraining) state += $"/{sessions}/{self.sessionKey.Count}/{pending}";
                if (state != lastPublished)
                {
                    try
                    {
                        await root.GetComponent<ServiceDiscoveryProxy>().RegisterToServiceDiscovery(Metadata(root, endpoint));
                        lastPublished = state;
                        registeredReady = ready;
                        registeredDrain = draining;
                    }
                    catch (Exception e)
                    {
                        lastPublished = null;
                        registeredReady = false;
                        registeredDrain = false;
                        Log.Warning($"gate admission metadata update failed: {e.Message}");
                    }
                }
                root = rootRef;
                if (root == null) return;
                self = root.GetComponent<GateSessionKeyComponent>();
                bool currentDrain = IsDrainRequested(self);
                sessions = LivePlayers(root);
                pending = Outstanding(root, self, sessions);
                if (currentDrain && !registeredDrain) ++pending;
                NodeMaintenance.Publish("gate", root.Name, self.BootId, registeredReady && HasRoute(self),
                    currentDrain, FreeSlots(self, sessions), sessions, pending, zone: root.Zone());
                await root.TimerComponent.WaitAsync(GateSessionKeyComponent.AdmissionPollMs);
                root = rootRef;
            }
        }
    }
}
