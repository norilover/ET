using System.Collections.Generic;
using MongoDB.Bson.Serialization.Attributes;

namespace ET.Server
{
    /// <summary>
    /// 物品背包组件
    /// </summary>
    [ComponentOf(typeof(Unit))]
    public class ItemComponent: Entity, IAwake, IDestroy, IDeserialize, ITransfer
    {
        /// <summary>
        /// 背包容量
        /// </summary>
        public int Capacity;
        
        /// <summary>
        /// 背包槽位列表（索引对应槽位号，值为物品EntityRef）
        /// </summary>
        [BsonIgnore]
        public List<EntityRef<Item>> SlotItems = new();

        // 当前同步业务回调收集的最终变化。迁服和 BSON 快照只带已提交数据。
        [BsonIgnore]
        public MongoDB.Bson.BsonDocument PendingItemChanges;

        [BsonIgnore]
        public bool AcceptItemChanges;

        [BsonIgnore]
        public int CapacityBeforeOperation;
    }
}
