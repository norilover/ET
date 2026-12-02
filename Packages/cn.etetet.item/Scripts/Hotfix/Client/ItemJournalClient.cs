using System;

namespace ET.Client
{
    public static class ItemJournalClient
    {
        public static ItemOperationToken NewOperation(ItemComponent bag)
        {
            if (!bag.HasJournalSnapshot || bag.ReceivedChanges != 0)
                throw new InvalidOperationException("Sync the bag before starting a new operation");
            return new ItemOperationToken(bag.JournalVersion, Guid.NewGuid().ToString("N"));
        }

        public static async ETTask EnterMap(ItemComponent bag)
        {
            ++bag.JournalSession;
            bag.Clear();
            bag.HasJournalSnapshot = false;
            bag.ReceivedChanges = 0;
            await Sync(bag);
        }

        public static async ETTask Sync(ItemComponent bag)
        {
            EntityRef<ItemComponent> bagRef = bag;
            long session = bag.JournalSession;
            var sender = bag.Root().GetComponent<ClientSenderComponent>();
            var snapshot = (M2C_SyncBagData)await sender.Call(C2M_SyncBagData.Create());
            if (snapshot.Error != ErrorCode.ERR_Success)
                throw new InvalidOperationException($"Bag sync failed: {snapshot.Error}");
            bag = bagRef;
            if (bag != null && bag.JournalSession == session) ApplySnapshot(bag, snapshot);
        }

        public static void ApplySnapshot(ItemComponent bag, M2C_SyncBagData snapshot)
        {
            if (bag.HasJournalSnapshot && (snapshot.Version < bag.JournalVersion ||
                (bag.ReceivedChanges != 0 && snapshot.Version == bag.JournalVersion))) return;
            bag.Clear();
            bag.SetCapacity(snapshot.Capacity);
            foreach (ItemData item in snapshot.Items)
            {
                bag.UpdateItem(item.ItemId, item.SlotIndex, item.ConfigId, item.Count);
            }
            bag.JournalVersion = snapshot.Version;
            bag.ReceivedChanges = 0;
            bag.HasJournalSnapshot = true;
        }

        // total == 0 是非持久化背包的普通通知。
        public static async ETTask<bool> AcceptNotice(ItemComponent bag, long version, int sequence, int total)
        {
            if (total == 0) return true;
            if (bag.HasJournalSnapshot && version <= bag.JournalVersion) return false;
            if (!bag.HasJournalSnapshot || version != bag.JournalVersion + 1 || sequence != bag.ReceivedChanges + 1
                || sequence < 1 || sequence > total)
            {
                await Sync(bag);
                return false;
            }
            return true;
        }

        public static void Applied(ItemComponent bag, long version, int sequence, int total)
        {
            if (total == 0) return;
            bag.ReceivedChanges = sequence;
            if (sequence != total) return;
            bag.ReceivedChanges = 0;
            bag.JournalVersion = version;
        }

        // 重试使用原 token 和参数。当应答已提交而增量未到全，先同步，再交还调用方。
        public static async ETTask<IResponse> Call(ItemComponent bag, ILocationRequest request)
        {
            EntityRef<ItemComponent> bagRef = bag;
            long session = bag.JournalSession;
            IResponse response = await bag.Root().GetComponent<ClientSenderComponent>().Call(request);
            long version = response switch
            {
                M2C_UseItem use => use.Version,
                M2C_MoveItem move => move.Version,
                M2C_DiscardItem discard => discard.Version,
                M2C_SortBag sort => sort.Version,
                _ => throw new ArgumentException("Unsupported bag operation", nameof(request))
            };
            bag = bagRef;
            if (bag != null && bag.JournalSession == session && (!bag.HasJournalSnapshot || bag.JournalVersion < version || bag.ReceivedChanges != 0))
                await Sync(bag);
            return response;
        }

        public static C2M_UseItem Use(this ItemOperationToken token, long itemId, int count)
        {
            C2M_UseItem request = C2M_UseItem.Create();
            request.OperationId = token.OperationId;
            request.ExpectedVersion = token.ExpectedVersion;
            request.ItemId = itemId;
            request.Count = count;
            return request;
        }

        public static C2M_MoveItem Move(this ItemOperationToken token, long itemId, int toSlot)
        {
            C2M_MoveItem request = C2M_MoveItem.Create();
            request.OperationId = token.OperationId;
            request.ExpectedVersion = token.ExpectedVersion;
            request.ItemId = itemId;
            request.ToSlot = toSlot;
            return request;
        }

        public static C2M_DiscardItem Discard(this ItemOperationToken token, long itemId, int count)
        {
            C2M_DiscardItem request = C2M_DiscardItem.Create();
            request.OperationId = token.OperationId;
            request.ExpectedVersion = token.ExpectedVersion;
            request.ItemId = itemId;
            request.Count = count;
            return request;
        }

        public static C2M_SortBag Sort(this ItemOperationToken token)
        {
            C2M_SortBag request = C2M_SortBag.Create();
            request.OperationId = token.OperationId;
            request.ExpectedVersion = token.ExpectedVersion;
            return request;
        }
    }
}
