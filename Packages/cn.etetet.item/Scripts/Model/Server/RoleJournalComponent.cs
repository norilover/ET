using System.Threading;
using MongoDB.Bson.Serialization.Attributes;

namespace ET.Server
{
    // 随角色传送的写入凭证。目标地图必须在对外提供服务前换取新的 Epoch。
    [ComponentOf(typeof(Unit))]
    public sealed class RoleJournalComponent : Entity, IAwake, ITransfer
    {
        public long RoleId;
        public long Admission;
        public int StorageZone;
        public long Epoch;

        // 普通协程锁超时会自动放行；存档互斥必须覆盖数据库返回及异常恢复全程。
        [BsonIgnore] public readonly SemaphoreSlim Access = new(1, 1);
        [BsonIgnore] public long Version;
        [BsonIgnore] public string LastOperationId;
        [BsonIgnore] public string LastIntent;
        [BsonIgnore] public bool RequiresRecovery;
        [BsonIgnore] public bool Leaving;
    }
}