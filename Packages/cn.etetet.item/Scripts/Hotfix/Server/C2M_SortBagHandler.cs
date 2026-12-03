namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class C2M_SortBagHandler : MessageLocationHandler<Unit, C2M_SortBag, M2C_SortBag>
    {
        protected override async ETTask Run(Unit unit, C2M_SortBag request, M2C_SortBag response)
        {
            if (unit.GetComponent<MapWriterComponent>() != null)
            {
                response.Error = await InventorySettlement.Apply(unit, request.OperationId, false, "sort", ItemHelper.SortBag);
                return;
            }
            response.Error = ItemHelper.SortBag(unit.GetComponent<ItemComponent>());
        }
    }
}