using MemoryPack;
using System.Collections.Generic;

namespace ET
{
    [MemoryPackable]
    [Message(Opcode.G2Map_EnterMap)]
    [ResponseType(nameof(Map2G_EnterMap))]
    public partial class G2Map_EnterMap : MessageObject, IRequest
    {
        public static G2Map_EnterMap Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<G2Map_EnterMap>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public long PlayerId { get; set; }
        [MemoryPackOrder(2)]
        public ActorId GateActorId { get; set; }
        [MemoryPackOrder(3)]
        public string MapName { get; set; }
        [MemoryPackOrder(4)]
        public long MapId { get; set; }
        [MemoryPackOrder(5)]
        public int UnitConfigId { get; set; }
        [MemoryPackOrder(6)]
        public long SessionEpoch { get; set; }
        [MemoryPackOrder(7)]
        public ActorId FailedActor { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.Map2G_EnterMap)]
    public partial class Map2G_EnterMap : MessageObject, IResponse
    {
        public static Map2G_EnterMap Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<Map2G_EnterMap>(isFromPool);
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
    [Message(Opcode.M2M_UnitTransferRequest)]
    [ResponseType(nameof(M2M_UnitTransferResponse))]
    public partial class M2M_UnitTransferRequest : MessageObject, IRequest, IEntityMessage
    {
        public static M2M_UnitTransferRequest Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<M2M_UnitTransferRequest>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public ActorId OldActorId { get; set; }
        [MemoryPackOrder(2)]
        public byte[] UnitBytes { get; set; }
        [MemoryPackOrder(3)]
        public List<byte[]> EntityBytes { get; set; } = new();

        [MemoryPackOrder(4)]
        public bool ChangeScene { get; set; }
        [MemoryPackOrder(5)]
        public long MoveId { get; set; }
        [MemoryPackOrder(6)]
        public long RoleId { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.M2M_UnitTransferResponse)]
    public partial class M2M_UnitTransferResponse : MessageObject, IResponse
    {
        public static M2M_UnitTransferResponse Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<M2M_UnitTransferResponse>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public int Error { get; set; }
        [MemoryPackOrder(2)]
        public string Message { get; set; }
        [MemoryPackOrder(3)]
        public ActorId NewActorId { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.G2Map_RebindSession)]
    [ResponseType(nameof(Map2G_RebindSession))]
    public partial class G2Map_RebindSession : MessageObject, ILocationRequest
    {
        public static G2Map_RebindSession Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<G2Map_RebindSession>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public ActorId GateActorId { get; set; }
        [MemoryPackOrder(2)]
        public long SessionEpoch { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.Map2G_RebindSession)]
    public partial class Map2G_RebindSession : MessageObject, ILocationResponse
    {
        public static Map2G_RebindSession Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<Map2G_RebindSession>(isFromPool);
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
    [Message(Opcode.G2Map_SessionInput)]
    [ResponseType(nameof(MessageResponse))]
    public partial class G2Map_SessionInput : MessageObject, ILocationRequest
    {
        public static G2Map_SessionInput Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<G2Map_SessionInput>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public long SessionEpoch { get; set; }
        [MemoryPackOrder(2)]
        public ActorId GateActorId { get; set; }
        [MemoryPackOrder(3)]
        public int Opcode { get; set; }
        [MemoryPackOrder(4)]
        public byte[] Payload { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.Map2Location_ResolveMove)]
    [ResponseType(nameof(Location2Map_ResolveMove))]
    public partial class Map2Location_ResolveMove : MessageObject, IRequest
    {
        public static Map2Location_ResolveMove Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<Map2Location_ResolveMove>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public long RoleId { get; set; }
        [MemoryPackOrder(2)]
        public long SessionEpoch { get; set; }
        [MemoryPackOrder(3)]
        public long MoveId { get; set; }
        [MemoryPackOrder(4)]
        public bool CancelPrepared { get; set; }
        [MemoryPackOrder(5)]
        public bool ReconcileAbandoned { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.Location2Map_ResolveMove)]
    public partial class Location2Map_ResolveMove : MessageObject, IResponse
    {
        public static Location2Map_ResolveMove Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<Location2Map_ResolveMove>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public int Error { get; set; }
        [MemoryPackOrder(2)]
        public string Message { get; set; }
        [MemoryPackOrder(3)]
        public ActorId Actor { get; set; }
        [MemoryPackOrder(4)]
        public bool Committed { get; set; }
        [MemoryPackOrder(5)]
        public long MoveId { get; set; }
        [MemoryPackOrder(6)]
        public ActorId Source { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.M2M_ActivateMove)]
    [ResponseType(nameof(Map2Map_ActivateMove))]
    public partial class M2M_ActivateMove : MessageObject, ILocationRequest
    {
        public static M2M_ActivateMove Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<M2M_ActivateMove>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public long MoveId { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.Map2Map_ActivateMove)]
    public partial class Map2Map_ActivateMove : MessageObject, ILocationResponse
    {
        public static Map2Map_ActivateMove Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<Map2Map_ActivateMove>(isFromPool);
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
    [Message(Opcode.M2M_ReleaseMoveSource)]
    public partial class M2M_ReleaseMoveSource : MessageObject, IMessage
    {
        public static M2M_ReleaseMoveSource Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<M2M_ReleaseMoveSource>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public long MoveId { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    public static partial class Opcode
    {
        public const ushort G2Map_EnterMap = 21301;
        public const ushort Map2G_EnterMap = 21302;
        public const ushort M2M_UnitTransferRequest = 21303;
        public const ushort M2M_UnitTransferResponse = 21304;
        public const ushort G2Map_RebindSession = 21305;
        public const ushort Map2G_RebindSession = 21306;
        public const ushort G2Map_SessionInput = 21307;
        public const ushort Map2Location_ResolveMove = 21308;
        public const ushort Location2Map_ResolveMove = 21309;
        public const ushort M2M_ActivateMove = 21310;
        public const ushort Map2Map_ActivateMove = 21311;
        public const ushort M2M_ReleaseMoveSource = 21312;
    }
}