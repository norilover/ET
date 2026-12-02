namespace ET.Client
{
    /// <summary>
    /// 背包数据同步响应Handler
    /// </summary>
    [MessageHandler(SceneType.Client)]
    public class M2C_SyncBagDataHandler : MessageHandler<Scene, M2C_SyncBagData>
    {
        protected override async ETTask Run(Scene scene, M2C_SyncBagData message)
        {
            if (message.Error != ErrorCode.ERR_Success)
            {
                Log.Error($"sync bag data failed: {message.Error} {message.Message}");
                return;
            }

            ItemComponent itemComponent = scene.GetComponent<ItemComponent>();
            if (itemComponent == null)
            {
                Log.Error("ItemComponent not found in scene");
                return;
            }

            ItemJournalClient.ApplySnapshot(itemComponent, message);

            Log.Debug($"bag data synced, capacity: {message.Capacity}, item count: {message.Items.Count}");
            
            await ETTask.CompletedTask;
        }
    }
}
