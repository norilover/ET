using ET.Client;
using ET.Server;

namespace ET.Test
{
    public class Item_AddStack_Test : ATestHandler
    {
        public override async ETTask<int> Handle(TestContext context)
        {
            await using TestFiberScope scope = await TestFiberScope.Create(context.Fiber, SceneType.TestCase, nameof(Item_AddStack_Test));
            Fiber testFiber = scope.TestFiber;

            Fiber robot = await TestHelper.CreateRobot(testFiber, $"{nameof(Item_AddStack_Test)}-{IdGenerater.Instance.GenerateId()}");
            Scene clientScene = robot.Root;
            
            Unit unit = TestHelper.GetServerUnit(testFiber, robot);
            
            Server.ItemComponent serverItem = unit.GetComponent<Server.ItemComponent>();
            Client.ItemComponent clientItem = clientScene.GetComponent<Client.ItemComponent>();
            EntityRef<Server.ItemComponent> serverItemRef = serverItem;
            EntityRef<Client.ItemComponent> clientItemRef = clientItem;
            
            EntityRef<Unit> unitRef = unit;
            EntityRef<Scene> clientSceneRef = clientScene;
            await ItemJournalClient.Sync(clientItem);
            clientScene = clientSceneRef;
            unit = unitRef;
            ETTask notices = WaitForTwoStacks(clientScene.GetComponent<ObjectWait>());
            await GrantTestItems(unit);
            await notices;
            serverItem = serverItemRef;
            clientItem = clientItemRef;
            
            if (serverItem.GetItemCount(10001) != 120)
            {
                return ErrorCode.ERR_ItemAddFailed;
            }

            if (serverItem.GetUsedSlotCount() != 2)
            {
                return ErrorCode.ERR_ItemAddFailed;
            }

            if (clientItem.GetItemCount(10001) != 120)
            {
                return ErrorCode.ERR_ItemAddFailed;
            }

            if (clientItem.GetUsedSlotCount() != 2)
            {
                return ErrorCode.ERR_ItemAddFailed;
            }

            int c1 = -1;
            int c2 = -1;
            int found = 0;
            foreach (var kv in clientItem.Children)
            {
                Client.Item it = kv.Value as Client.Item;
                if (it.ConfigId == 10001)
                {
                    if (found == 0)
                    {
                        c1 = it.Count;
                        found = 1;
                    }
                    else if (found == 1)
                    {
                        c2 = it.Count;
                        found = 2;
                    }
                }
            }

            if (found != 2)
            {
                return ErrorCode.ERR_ItemAddFailed;
            }

            bool countsOk = (c1 == 99 && c2 == 21) || (c1 == 21 && c2 == 99);
            if (!countsOk)
            {
                return ErrorCode.ERR_ItemAddFailed;
            }

            return ErrorCode.ERR_Success;
        }

        private static async ETTask WaitForTwoStacks(ObjectWait wait)
        {
            EntityRef<ObjectWait> waitRef = wait;
            await wait.Wait<Wait_M2C_UpdateItem>();
            wait = waitRef;
            await wait.Wait<Wait_M2C_UpdateItem>();
        }

        internal static async ETTask GrantTestItems(Unit unit)
        {
            long version = unit.GetComponent<RoleJournalComponent>()?.Version ?? 0;
            var result = await ItemJournalExecutor.Execute(unit, version, System.Guid.NewGuid().ToString("N"),
                "test:grant:10001:120", bag =>
                {
                    ItemHelper.AddItem(bag, 10001, 120, ItemChangeReason.QuestReward);
                    return ErrorCode.ERR_Success;
                });
            if (result.Error != ErrorCode.ERR_Success)
            {
                throw new System.InvalidOperationException($"test item grant failed: {result.Error}");
            }
        }
    }
}
