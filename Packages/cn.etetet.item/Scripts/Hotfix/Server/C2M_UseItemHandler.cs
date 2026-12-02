namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class C2M_UseItemHandler : MessageLocationHandler<Unit, C2M_UseItem, M2C_UseItem>
    {
        protected override async ETTask Run(Unit unit, C2M_UseItem request, M2C_UseItem response)
        {
            long itemId = request.ItemId;
            int count = request.Count;
            (response.Error, response.Version) = await ItemJournalExecutor.Execute(unit, request.ExpectedVersion,
                request.OperationId, System.FormattableString.Invariant($"use:{itemId}:{count}"), itemComponent =>
                {
                    if (count <= 0) return ErrorCode.ERR_ItemUseCountInvalid;
                    Item item = itemComponent.GetItemById(itemId);
                    if (item == null) return ErrorCode.ERR_ItemNotFound;
                    if (item.Count < count) return ErrorCode.ERR_ItemNotEnough;
                    return ItemHelper.RemoveItem(itemComponent, item.ConfigId, count, ItemChangeReason.UseItem)
                        ? ErrorCode.ERR_Success : ErrorCode.ERR_ItemUseFailed;
                });
        }
    }
}
