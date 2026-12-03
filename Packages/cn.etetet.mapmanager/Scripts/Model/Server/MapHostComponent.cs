using System.Collections.Generic;

namespace ET.Server
{
    [ComponentOf(typeof(Scene))]
    public class MapHostComponent : Entity, IAwake
    {
        public const string BootMetadata = "MapHostBoot";
        public const string SlotsMetadata = "MapHostSlots";
        public const string UsedMetadata = "MapHostUsed";
        public const int AdvertiseIntervalMs = 1000;
        public string DrainFile;
        public string CapacityFile;
        public string Boot;
        public int Slots;
        public int Creating;
        public long LeaseDeadline;
        public string Types;
        public const string TypesMetadata = "MapHostTypes";
        public const string DrainingMetadata = "MapHostDraining";
        public const string DrainedMetadata = "MapHostDrained";
        public readonly Dictionary<long, long> Fibers = new();
    }
}