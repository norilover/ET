using System.Collections.Generic;

namespace ET.Server
{
    // 每种地图一个MapInfo，MapInfo管理多个MapCopy
    [ChildOf(typeof(MapManagerComponent))]
    public class MapInfo: Entity, IAwake<string>
    {
        public string MapName;
    }
    
    public enum MapCopyStatus
    {
        Running = 1,
        // 等待结束
        WaitFinish = 2,
        // 结束
        Finished = 3,
        // 等待合线
        WaitMerge = 4,
    }
    
    // 地图副本或者分线，一个MapCopy对应一个Fiber
    [ChildOf(typeof(MapInfo))]
    public class MapCopy: Entity, IAwake<long>, IDestroy
    {
        // 该副本已经进入的所有玩家
        public HashSet<long> Players = new();
        
        // 等待进入的玩家, key 为玩家id，value为进入副本的时间
        public Dictionary<long, long> WaitEnterPlayer = new();
        public Dictionary<long, long> WaitAllocations = new();
        
        public MapCopyStatus Status = MapCopyStatus.Running;

        public long MergeTime = 0;

        public long FiberId;
        public long MapLease;
        public ActorId MapActor;
        public ActorId HostActor;
        public string HostName;
        public string HostBoot;
        public long CreationId;
        public bool Restored;
    }
    
    
    
    [ComponentOf(typeof(Scene))]
    public class MapManagerComponent: Entity, IAwake
    {
        public const int LeaseMs = 16000;
        public const int PendingGraceMs = 60000;
        public string Boot;
        public long Epoch;
        public long RestoringEpoch;
        public long Deadline;
        public bool Ready;
        public bool HandoffPending;
        public int Requests;
        public string LastRefusedHost;
        public long HostRetryAfter;
        public string DrainFile;
        public const int RemovalRetryMs = 5000;
        public bool RemoteAllocation;
        public Dictionary<string, EntityRef<MapInfo>> MapInfos = new();
    }
}
