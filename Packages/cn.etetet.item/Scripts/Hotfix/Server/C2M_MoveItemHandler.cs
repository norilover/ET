namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class C2M_MoveItemHandler : MessageLocationHandler<Unit, C2M_MoveItem, M2C_MoveItem>
    {
        protected override async ETTask Run(Unit unit, C2M_MoveItem request, M2C_MoveItem response)
        {
            long itemId = request.ItemId;
            int slot = request.ToSlot;
            (response.Error, response.Version) = await ItemJournalExecutor.Execute(unit, request.ExpectedVersion,
                request.OperationId, System.FormattableString.Invariant($"move:{itemId}:{slot}"), bag => ItemHelper.MoveItem(bag, itemId, slot));
        }
    }
}
