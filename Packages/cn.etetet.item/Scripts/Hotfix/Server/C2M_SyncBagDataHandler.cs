namespace ET.Server
{
    /// <summary>
    /// 同步背包数据Handler
    /// </summary>
    [FriendOf(typeof(UnitGateInfoComponent))]
    [MessageHandler(SceneType.Map)]
    public class C2M_SyncBagDataHandler : MessageLocationHandler<Unit, C2M_SyncBagData, M2C_SyncBagData>
    {
        protected override async ETTask Run(Unit unit, C2M_SyncBagData request, M2C_SyncBagData response)
        {
            if (unit.GetComponent<MapWriterComponent>() != null)
            {
                EntityRef<Unit> unitRef = unit;
                var current = await MapRoleProgressStore.ReadBinding(unit, unit.GetComponent<UnitGateInfoComponent>().SessionEpoch);
                unit = unitRef;
                if (unit == null || current == null)
                {
                    response.Error = ErrorCode.ERR_Cancel;
                    return;
                }
                if (current.TryGetValue("Bag", out var bag))
                {
                    InventorySettlement.Restore(unit, bag.AsBsonBinaryData.Bytes, current["BagRevision"].ToInt64(), false);
                }
            }
            ItemComponent itemComponent = unit.GetComponent<ItemComponent>();

            // 设置背包容量
            response.Capacity = itemComponent.Capacity;

            ItemHelper.FillSnapshot(itemComponent, response.Items);
        }
    }
}
