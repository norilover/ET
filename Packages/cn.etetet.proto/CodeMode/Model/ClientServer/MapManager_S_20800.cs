using MemoryPack;
using System.Collections.Generic;

namespace ET
{
    [MemoryPackable]
    [Message(Opcode.MapHost_CreateRequest)]
    [ResponseType(nameof(MapHost_CreateResponse))]
    public partial class MapHost_CreateRequest : MessageObject, IRequest
    {
        public static MapHost_CreateRequest Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<MapHost_CreateRequest>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public string MapName { get; set; }
        [MemoryPackOrder(2)]
        public long MapId { get; set; }
        [MemoryPackOrder(3)]
        public long CreationId { get; set; }
        [MemoryPackOrder(4)]
        public string HostBoot { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.MapHost_CreateResponse)]
    public partial class MapHost_CreateResponse : MessageObject, IResponse
    {
        public static MapHost_CreateResponse Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<MapHost_CreateResponse>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public int Error { get; set; }
        [MemoryPackOrder(2)]
        public string Message { get; set; }
        [MemoryPackOrder(3)]
        public ActorId MapActorId { get; set; }
        [MemoryPackOrder(4)]
        public long LeaseId { get; set; }
        [MemoryPackOrder(5)]
        public bool Accepting { get; set; }
        [MemoryPackOrder(6)]
        public bool Retired { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.MapHost_RemoveRequest)]
    [ResponseType(nameof(MapHost_RemoveResponse))]
    public partial class MapHost_RemoveRequest : MessageObject, IRequest
    {
        public static MapHost_RemoveRequest Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<MapHost_RemoveRequest>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public long CreationId { get; set; }
        [MemoryPackOrder(2)]
        public string HostBoot { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.MapHost_RemoveResponse)]
    public partial class MapHost_RemoveResponse : MessageObject, IResponse
    {
        public static MapHost_RemoveResponse Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<MapHost_RemoveResponse>(isFromPool);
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
    [Message(Opcode.Map_QueryAdmission)]
    [ResponseType(nameof(Map_QueryAdmissionResponse))]
    public partial class Map_QueryAdmission : MessageObject, IRequest
    {
        public static Map_QueryAdmission Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<Map_QueryAdmission>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    [MemoryPackable]
    [Message(Opcode.Map_QueryAdmissionResponse)]
    public partial class Map_QueryAdmissionResponse : MessageObject, IResponse
    {
        public static Map_QueryAdmissionResponse Create(bool isFromPool = false)
        {
            return ObjectPool.Fetch<Map_QueryAdmissionResponse>(isFromPool);
        }

        [MemoryPackOrder(0)]
        public int RpcId { get; set; }
        [MemoryPackOrder(1)]
        public int Error { get; set; }
        [MemoryPackOrder(2)]
        public string Message { get; set; }
        [MemoryPackOrder(3)]
        public long LeaseId { get; set; }
        [MemoryPackOrder(4)]
        public bool Accepting { get; set; }
        [MemoryPackOrder(5)]
        public bool Retired { get; set; }
        [MemoryPackOrder(6)]
        public bool HostDraining { get; set; }
        public override void Dispose()
        {
            ObjectPool.Recycle(this);
        }
    }

    public static partial class Opcode
    {
        public const ushort MapHost_CreateRequest = 20801;
        public const ushort MapHost_CreateResponse = 20802;
        public const ushort MapHost_RemoveRequest = 20803;
        public const ushort MapHost_RemoveResponse = 20804;
        public const ushort Map_QueryAdmission = 20805;
        public const ushort Map_QueryAdmissionResponse = 20806;
    }
}