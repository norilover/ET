using System;
using System.Collections.Generic;
using System.Globalization;
using MongoDB.Bson;

namespace ET.Server
{
    public static class ItemJournalCodec
    {
        private const string CapacityKey = "bagCapacity";
        private const string ItemPrefix = "bagItem_";

        private static string ItemKey(long id) => ItemPrefix + id.ToString(CultureInfo.InvariantCulture);

        private static BsonDocument ItemValue(Item item, int count) => new()
        {
            { "id", item.Id }, { "slot", item.SlotIndex }, { "config", item.ConfigId }, { "count", count }
        };

        public static BsonDocument Capture(ItemComponent bag)
        {
            BsonDocument state = new() { { CapacityKey, bag.Capacity } };
            foreach (Entity entity in bag.Children.Values)
            {
                if (entity is Item item)
                {
                    state.Add(ItemKey(item.Id), ItemValue(item, item.Count));
                }
            }
            return state;
        }

        public static void Restore(ItemComponent bag, BsonDocument state)
        {
            int capacity = state[CapacityKey].AsInt32;
            HashSet<int> slots = new();
            if (capacity < 0)
            {
                throw new InvalidOperationException("Invalid stored bag capacity");
            }
            List<BsonDocument> items = new();
            foreach (BsonElement field in state)
            {
                if (!field.Name.StartsWith(ItemPrefix, StringComparison.Ordinal))
                {
                    continue;
                }
                BsonDocument value = field.Value.AsBsonDocument;
                int slot = value["slot"].AsInt32;
                long id = value["id"].AsInt64;
                if (field.Name != ItemKey(id) || slot < 0 || slot >= capacity || !slots.Add(slot)
                    || value["count"].AsInt32 <= 0 || value["config"].AsInt32 <= 0)
                {
                    throw new InvalidOperationException($"Invalid stored item: {field.Name}");
                }
                items.Add(value);
            }

            // 中断的原地修改可能遗留未放入槽位的子实体。
            foreach (Entity child in new List<Entity>(bag.Children.Values))
            {
                if (child is Item item)
                {
                    item.Dispose();
                }
            }
            bag.SlotItems.Clear();
            bag.SetCapacity(capacity);
            foreach (BsonDocument value in items)
            {
                Item item = bag.AddChildWithId<Item>(value["id"].AsInt64);
                item.ConfigId = value["config"].AsInt32;
                item.Count = value["count"].AsInt32;
                bag.SetSlotItem(value["slot"].AsInt32, item);
            }
        }

        public static void RequireMutation(ItemComponent bag)
        {
            if (!bag.AcceptItemChanges && bag.GetParent<Unit>().GetComponent<RoleJournalComponent>() != null)
            {
                throw new InvalidOperationException("Persistent bag writes require ItemJournalExecutor.Execute");
            }
        }

        public static void Begin(ItemComponent bag)
        {
            if (bag.PendingItemChanges != null)
            {
                throw new InvalidOperationException("Nested bag operation");
            }
            bag.PendingItemChanges = new BsonDocument();
            bag.AcceptItemChanges = true;
            bag.CapacityBeforeOperation = bag.Capacity;
        }

        public static bool RecordItem(ItemComponent bag, Item item, int count)
        {
            if (bag.PendingItemChanges == null)
            {
                return false;
            }
            if (!bag.AcceptItemChanges) throw new InvalidOperationException("Bag operation is sealed");
            bag.PendingItemChanges[ItemKey(item.Id)] = ItemValue(item, count);
            return true;
        }

        public static bool RecordCapacity(ItemComponent bag)
        {
            if (bag.PendingItemChanges == null)
            {
                return false;
            }
            if (!bag.AcceptItemChanges) throw new InvalidOperationException("Bag operation is sealed");
            bag.PendingItemChanges[CapacityKey] = bag.Capacity;
            return true;
        }

        public static BsonDocument Changes(ItemComponent bag)
        {
            bag.AcceptItemChanges = false;
            BsonDocument changes = new();
            foreach (BsonElement field in bag.PendingItemChanges)
            {
                bool removed = field.Name != CapacityKey && field.Value.AsBsonDocument["count"].AsInt32 == 0;
                changes.Add(field.Name, removed ? BsonNull.Value : field.Value);
            }
            return changes;
        }

        public static void End(ItemComponent bag, bool publish)
        {
            BsonDocument pending = bag.PendingItemChanges;
            bag.PendingItemChanges = null;
            bag.AcceptItemChanges = false;
            if (!publish || pending == null)
            {
                return;
            }
            Unit unit = bag.GetParent<Unit>();
            long version = unit.GetComponent<RoleJournalComponent>().Version;
            int sequence = 0;
            bool capacityChanged = pending.Contains(CapacityKey);
            bool shrank = bag.Capacity < bag.CapacityBeforeOperation;
            if (capacityChanged && !shrank)
                PublishCapacity(unit, bag.Capacity, version, ++sequence, pending.ElementCount);
            foreach (BsonElement field in pending)
            {
                if (field.Name == CapacityKey)
                {
                    continue;
                }
                BsonDocument item = field.Value.AsBsonDocument;
                M2C_UpdateItem notice = M2C_UpdateItem.Create();
                notice.Version = version;
                notice.Sequence = ++sequence;
                notice.TotalChanges = pending.ElementCount;
                notice.ItemId = item["id"].AsInt64;
                notice.SlotIndex = item["slot"].AsInt32;
                notice.ConfigId = item["config"].AsInt32;
                notice.Count = item["count"].AsInt32;
                MapMessageHelper.NoticeClient(unit, notice, NoticeType.Self);
            }
            if (capacityChanged && shrank)
                PublishCapacity(unit, bag.Capacity, version, ++sequence, pending.ElementCount);
        }

        private static void PublishCapacity(Unit unit, int capacity, long version, int sequence, int total)
        {
            M2C_UpdateBagCapacity message = M2C_UpdateBagCapacity.Create();
            message.Capacity = capacity;
            message.Version = version;
            message.Sequence = sequence;
            message.TotalChanges = total;
            MapMessageHelper.NoticeClient(unit, message, NoticeType.Self);
        }
    }
}
