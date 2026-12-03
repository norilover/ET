using MemoryPack;
using System.Collections.Generic;

namespace ET
{
    [MemoryPackable]
    [Message(Opcode.G2Map_Logout)]
    [ResponseType(nameof(Map2G_Logout))]
    public partial class G2Map_Logout : MessageObject, ILocationRequest
    {
        public static G2Map_Logout Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<G2Map_Logout>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public long SessionEpoch { get; set; }
        [MemoryPackOrder(2)]
        public ActorId GateActorId { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.Map2G_Logout)]
    public partial class Map2G_Logout : MessageObject, ILocationResponse
    {
        public static Map2G_Logout Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<Map2G_Logout>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public int Error { get; set; }
        [MemoryPackOrder(2)]
        public string Message { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    // 调用方须使用同一结算号重试。仅内网玩法服务可以发奖。
    [MemoryPackable]
    [Message(Opcode.A2Map_GrantItemReward)]
    [ResponseType(nameof(Map2A_GrantItemReward))]
    public partial class A2Map_GrantItemReward : MessageObject, ILocationRequest
    {
        public static A2Map_GrantItemReward Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<A2Map_GrantItemReward>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public long OperationId { get; set; }
        [MemoryPackOrder(2)]
        public int ItemConfigId { get; set; }
        [MemoryPackOrder(3)]
        public int Count { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.Map2A_GrantItemReward)]
    public partial class Map2A_GrantItemReward : MessageObject, ILocationResponse
    {
        public static Map2A_GrantItemReward Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<Map2A_GrantItemReward>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public int Error { get; set; }
        [MemoryPackOrder(2)]
        public string Message { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.Map2Location_CloseRole)]
    [ResponseType(nameof(Location2Map_CloseRole))]
    public partial class Map2Location_CloseRole : MessageObject, IRequest
    {
        public static Map2Location_CloseRole Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<Map2Location_CloseRole>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public long RoleId { get; set; }
        [MemoryPackOrder(2)]
        public long SessionEpoch { get; set; }
        [MemoryPackOrder(3)]
        public long Writer { get; set; }
        [MemoryPackOrder(4)]
        public ActorId UnitActor { get; set; }
        [MemoryPackOrder(5)]
        public long ExpiredSessionMapLease { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.Location2Map_CloseRole)]
    public partial class Location2Map_CloseRole : MessageObject, IResponse
    {
        public static Location2Map_CloseRole Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<Location2Map_CloseRole>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public int Error { get; set; }
        [MemoryPackOrder(2)]
        public string Message { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    public static partial class Opcode
    {
        public const ushort G2Map_Logout = 21201;
        public const ushort Map2G_Logout = 21202;
        public const ushort A2Map_GrantItemReward = 21203;
        public const ushort Map2A_GrantItemReward = 21204;
        public const ushort Map2Location_CloseRole = 21205;
        public const ushort Location2Map_CloseRole = 21206;
    }
}