using MemoryPack;

namespace ET
{
    // GateMap 是当前 Gate 创建的同进程子 Fiber，通过 ProcessInnerSender 直接传递消息实例。
    public partial class G2Map_EnterMap
    {
        [MemoryPackIgnore]
        public long RoleId { get; set; }

        [MemoryPackIgnore]
        public long Admission { get; set; }
    }
}
