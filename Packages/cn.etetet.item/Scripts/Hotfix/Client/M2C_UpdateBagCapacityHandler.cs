namespace ET.Client
{
    [MessageHandler(SceneType.Client)]
    public class M2C_UpdateBagCapacityHandler : MessageHandler<Scene, M2C_UpdateBagCapacity>
    {
        protected override async ETTask Run(Scene scene, M2C_UpdateBagCapacity message)
        {
            ItemComponent itemComponent = scene.GetComponent<ItemComponent>();
            if (itemComponent == null)
            {
                Log.Error("ItemComponent not found in scene");
                return;
            }

            EntityRef<ItemComponent> bagRef = itemComponent;
            if (!await ItemJournalClient.AcceptNotice(itemComponent, message.Version, message.Sequence, message.TotalChanges)) return;
            itemComponent = bagRef;
            if (itemComponent == null) return;
            itemComponent.SetCapacity(message.Capacity);
            ItemJournalClient.Applied(itemComponent, message.Version, message.Sequence, message.TotalChanges);

            await ETTask.CompletedTask;
        }
    }
}