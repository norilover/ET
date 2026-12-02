namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class C2M_SyncBagDataHandler : MessageLocationHandler<Unit, C2M_SyncBagData, M2C_SyncBagData>
    {
        protected override async ETTask Run(Unit unit, C2M_SyncBagData request, M2C_SyncBagData response)
        {
            await ItemJournalExecutor.Read(unit, (bag, version) =>
            {
                response.Version = version;
                response.Capacity = bag.Capacity;
                foreach (EntityRef<Item> itemRef in bag.SlotItems)
                {
                    Item item = itemRef;
                    if (item == null) continue;
                    ItemData data = ItemData.Create();
                    data.ItemId = item.Id;
                    data.SlotIndex = item.SlotIndex;
                    data.ConfigId = item.ConfigId;
                    data.Count = item.Count;
                    response.Items.Add(data);
                }
            });
        }
    }
}
