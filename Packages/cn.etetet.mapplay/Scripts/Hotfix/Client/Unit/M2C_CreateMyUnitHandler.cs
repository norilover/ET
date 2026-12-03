namespace ET.Client
{
	[MessageHandler(SceneType.Current)]
	public class M2C_CreateMyUnitHandler: MessageHandler<Scene, M2C_CreateMyUnit>
	{
		protected override async ETTask Run(Scene currentScene, M2C_CreateMyUnit message)
		{
			if (message.HasInventory)
			{
				ItemComponent bag = currentScene.Root().GetComponent<ItemComponent>();
				bag.Clear();
				bag.SetCapacity(message.BagCapacity);
				foreach (ItemData entry in message.BagItems)
				{
					bag.UpdateItem(entry.ItemId, entry.SlotIndex, entry.ConfigId, entry.Count);
				}
			}
			// 通知场景切换协程继续往下走
			currentScene.GetComponent<ObjectWait>().Notify(new Wait_CreateMyUnit() {Message = message});
			await ETTask.CompletedTask;
		}
	}
}
