namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class C2M_UseItemHandler : MessageLocationHandler<Unit, C2M_UseItem, M2C_UseItem>
    {
        protected override async ETTask Run(Unit unit, C2M_UseItem request, M2C_UseItem response)
        {
            int count = request.Count;
            long itemId = request.ItemId;
            if (unit.GetComponent<MapWriterComponent>() != null)
            {
                response.Error = await InventorySettlement.Apply(unit, request.OperationId, false, $"use/{itemId}/{count}",
                        bag => Use(bag, itemId, count));
                return;
            }
            response.Error = Use(unit.GetComponent<ItemComponent>(), itemId, count);
        }

        private static int Use(ItemComponent bag, long itemId, int count)
        {
            if (count <= 0) return ErrorCode.ERR_ItemUseCountInvalid;
            Item item = bag.GetItemById(itemId);
            if (item == null) return ErrorCode.ERR_ItemNotFound;
            if (item.Count < count) return ErrorCode.ERR_ItemNotEnough;
            return ItemHelper.RemoveItem(bag, item.ConfigId, count, ItemChangeReason.UseItem)
                    ? ErrorCode.ERR_Success : ErrorCode.ERR_ItemUseFailed;
        }
    }
}