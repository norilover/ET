namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class C2M_DiscardItemHandler : MessageLocationHandler<Unit, C2M_DiscardItem, M2C_DiscardItem>
    {
        protected override async ETTask Run(Unit unit, C2M_DiscardItem request, M2C_DiscardItem response)
        {
            long itemId = request.ItemId;
            int count = request.Count;
            (response.Error, response.Version) = await ItemJournalExecutor.Execute(unit, request.ExpectedVersion,
                request.OperationId, System.FormattableString.Invariant($"discard:{itemId}:{count}"), bag =>
                {
                    if (count <= 0) return ErrorCode.ERR_ItemUseCountInvalid;
                    Item item = bag.GetItemById(itemId);
                    if (item == null) return ErrorCode.ERR_ItemNotFound;
                    if (count >= item.Count)
                    {
                        ItemHelper.RemoveItemById(bag, itemId, ItemChangeReason.DropItem);
                    }
                    else
                    {
                        item.ReduceCount(count);
                        ItemHelper.NotifyItemUpdate(bag, item);
                    }
                    return ErrorCode.ERR_Success;
                });
        }
    }
}
