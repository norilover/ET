namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class C2M_MoveItemHandler : MessageLocationHandler<Unit, C2M_MoveItem, M2C_MoveItem>
    {
        protected override async ETTask Run(Unit unit, C2M_MoveItem request, M2C_MoveItem response)
        {
            long itemId = request.ItemId;
            int slot = request.ToSlot;
            if (unit.GetComponent<MapWriterComponent>() != null)
            {
                response.Error = await InventorySettlement.Apply(unit, request.OperationId, false, $"move/{itemId}/{slot}",
                        bag => ItemHelper.MoveItem(bag, itemId, slot));
                return;
            }
            response.Error = ItemHelper.MoveItem(unit.GetComponent<ItemComponent>(), itemId, slot);
        }
    }
}