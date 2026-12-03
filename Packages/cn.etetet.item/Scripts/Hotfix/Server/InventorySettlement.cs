using System;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Server
{
    [FriendOf(typeof(Item))]
    [FriendOf(typeof(ItemComponent))]
    public static class InventorySettlement
    {
        // RPC operation numbers are scoped to client or server so clients cannot occupy reward keys.
        private const string ResultCollection = "RoleInventoryResult";

        public static void Restore(Unit unit, byte[] bytes, long revision, bool notify)
        {
            ItemComponent bag = unit.GetComponent<ItemComponent>();
            if (revision <= bag.CommittedRevision) return;

            using Unit scratch = unit.GetParent<UnitComponent>().AddChild<Unit, int>(unit.ConfigId);
            ItemComponent saved = MongoHelper.Deserialize<ItemComponent>(bytes);
            scratch.AddComponent(saved);
            for (int index = 0; index < bag.SlotItems.Count; index++)
            {
                Item previous = bag.GetItemBySlot(index);
                if (previous == null) continue;
                Item next = saved.GetItemById(previous.Id);
                if (next != null && next.SlotIndex == index) continue;
                if (notify) ItemHelper.NotifyItemRemove(bag, previous);
                bag.ClearSlot(index);
                if (next == null) previous.Dispose();
            }

            if (bag.Capacity != saved.Capacity)
            {
                bag.SetCapacity(saved.Capacity);
                if (notify) ItemHelper.NotifyCapacityChange(bag);
            }
            for (int index = 0; index < saved.SlotItems.Count; index++)
            {
                Item entry = saved.GetItemBySlot(index);
                if (entry == null) continue;
                Item target = bag.GetItemById(entry.Id);
                if (target != null && target.SlotIndex == index && target.ConfigId == entry.ConfigId && target.Count == entry.Count)
                    continue;
                if (target == null)
                {
                    bag.AddChild(entry);
                    target = entry;
                }
                target.ConfigId = entry.ConfigId;
                target.Count = entry.Count;
                bag.SetSlotItem(index, target);
                if (notify) ItemHelper.NotifyItemUpdate(bag, target);
            }
            bag.CommittedRevision = revision;
        }

        // A detached copy is attached to a private scratch Unit only while applying existing bag rules.
        private static (int Error, byte[] Bag) Stage(Unit unit, byte[] before, Func<ItemComponent, int> change)
        {
            using Unit scratch = unit.GetParent<UnitComponent>().AddChild<Unit, int>(unit.ConfigId);
            ItemComponent copy = MongoHelper.Deserialize<ItemComponent>(before);
            scratch.AddComponent(copy);
            copy.SuppressNotifications = true;
            int error = change(copy);
            return (error, error == ErrorCode.ERR_Success ? MongoHelper.Serialize(copy) : before);
        }

        public static async ETTask<int> Apply(Unit unit, long operationId, bool reward, string parameters,
                Func<ItemComponent, int> change)
        {
            if (operationId == 0)
            {
                if (reward) return ErrorCode.ERR_ItemOperationConflict;
                // Legacy clients send no operation id. Their one call still commits atomically.
                operationId = IdGenerater.Instance.GenerateId();
            }

            var rows = MapRoleProgressStore.Collection(unit.Root());
            var receipts = rows.Database.GetCollection<BsonDocument>(ResultCollection);
            long roleId = unit.Id;
            var key = new BsonDocument { { "Role", roleId }, { "Reward", reward }, { "Operation", operationId } };
            BsonDocument receiptFilter = new("_id", key);
            BsonDocument owner = MapRoleProgressStore.WriterFilter(unit).Add("Move", new BsonDocument("$exists", false));
            EntityRef<Unit> unitRef = unit;
            using IClientSessionHandle session = await rows.Database.Client.StartSessionAsync();
            session.StartTransaction(new TransactionOptions(readConcern: ReadConcern.Snapshot, writeConcern: WriteConcern.WMajority));
            try
            {
                BsonDocument receipt = await receipts.Find(session, receiptFilter).FirstOrDefaultAsync();
                BsonDocument current = await rows.Find(session, owner).FirstOrDefaultAsync();
                if (current == null) throw new InvalidOperationException("inventory ownership changed");
                unit = unitRef;
                if (unit == null) throw new InvalidOperationException("unit disposed during settlement");

                long revision = current.GetValue("BagRevision", 0L).ToInt64();
                if (receipt != null)
                {
                    bool same = receipt["Parameters"].AsString == parameters;
                    await session.AbortTransactionAsync();
                    unit = unitRef;
                    if (unit != null && current.TryGetValue("Bag", out BsonValue latest))
                    {
                        Restore(unit, latest.AsBsonBinaryData.Bytes, revision, true);
                    }
                    return same ? receipt["Result"].AsInt32 : ErrorCode.ERR_ItemOperationConflict;
                }

                byte[] before = current.TryGetValue("Bag", out BsonValue saved)
                    ? saved.AsBsonBinaryData.Bytes : MongoHelper.Serialize(unit.GetComponent<ItemComponent>());
                (int result, byte[] after) = Stage(unit, before, change);
                // Writing this document in the same transaction conflicts with map/session handoff.
                UpdateResult write = await rows.UpdateOneAsync(session, owner, new BsonDocument
                {
                    { "$set", new BsonDocument("Bag", new BsonBinaryData(after)) },
                    { "$inc", new BsonDocument("BagRevision", 1L) }
                });
                if (write.MatchedCount != 1) throw new InvalidOperationException("inventory write owner expired");
                await receipts.InsertOneAsync(session, new BsonDocument
                {
                    { "_id", key }, { "Parameters", parameters }, { "Result", result }
                });
                await session.CommitTransactionAsync();
                unit = unitRef;
                if (unit != null) Restore(unit, after, checked(revision + 1), true);
                return result;
            }
            catch
            {
                if (session.IsInTransaction) await session.AbortTransactionAsync();
                throw;
            }
        }

        public static async ETTask<int> Grant(Unit unit, long operationId, int configId, int count)
        {
            if (operationId == 0 || count <= 0 || unit.GetComponent<MapWriterComponent>() == null)
            {
                return ErrorCode.ERR_ItemAddFailed;
            }
            return await Apply(unit, operationId, true, $"grant/{configId}/{count}", bag =>
            {
                ItemConfig config = bag.Fiber().GetSingleton<ItemConfigCategory>().GetOrDefault(configId);
                if (config == null || config.MaxStack <= 0) return ErrorCode.ERR_ItemAddFailed;
                long available = 0;
                foreach (EntityRef<Item> itemRef in bag.SlotItems)
                {
                    Item item = itemRef;
                    if (item == null) available += config.MaxStack;
                    else if (item.ConfigId == configId) available += config.MaxStack - item.Count;
                }
                if (available < count) return ErrorCode.ERR_ItemAddFailed;
                ItemHelper.AddItem(bag, configId, count, ItemChangeReason.SystemReward);
                return ErrorCode.ERR_Success;
            });
        }
    }
}