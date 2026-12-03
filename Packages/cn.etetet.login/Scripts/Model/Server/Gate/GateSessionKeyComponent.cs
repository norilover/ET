using System.Collections.Generic;

namespace ET.Server
{
    [ComponentOf(typeof(Scene))]
    public class GateSessionKeyComponent : Entity, IAwake
    {
        public string BootId;
        public bool IsDraining;
        public long RouteValidUntil;
        public long OwnershipRevision;
        public long EmptyRevision = -1;
        public const string ReadyMetadata = "GateReady";
        public const int RouteProbeMs = 3000;
        public const int RouteFreshMs = 10000;
        public const int OfflineGraceMilliseconds = 60000;
        public string DrainFile;
        public int Capacity = int.MaxValue;
        public int PendingRequests;
        public int PendingReservations;
        public const int AdmissionPollMs = 1000;
        public const string FreeMetadata = "GateFreeSessions";
        public const string DrainingMetadata = "GateDraining";
        public const int TicketMilliseconds = 20000;
        public const int LeaseMilliseconds = 20000;
        public readonly Dictionary<long, string> sessionKey = new();
    }
}