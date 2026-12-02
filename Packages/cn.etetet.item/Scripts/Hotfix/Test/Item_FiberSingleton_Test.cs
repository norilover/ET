using System;
using System.Collections.Generic;
using System.Linq;
using ET.Server;

namespace ET.Test
{
    public class Item_FiberSingleton_Test : ATestHandler
    {
        public override async ETTask<int> Handle(TestContext context)
        {
            await using TestFiberScope scope = await TestFiberScope.Create(context.Fiber, SceneType.TestCase, nameof(Item_FiberSingleton_Test));
            Fiber testFiber = scope.TestFiber;

            Fiber robot = await TestHelper.CreateRobot(testFiber, $"{nameof(Item_FiberSingleton_Test)}-{IdGenerater.Instance.GenerateId()}");
            Unit unit = TestHelper.GetServerUnit(testFiber, robot);
            ItemComponent itemComponent = unit.GetComponent<ItemComponent>();
            EntityRef<ItemComponent> itemRef = itemComponent;
            Fiber itemFiber = unit.Fiber();
            ItemConfig globalConfig = itemFiber.GetSingleton<ItemConfigCategory>().Get(10001);
            ItemConfigCategory mockCategory = new ItemConfigCategory(new Dictionary<int, ItemConfig>
            {
                [10001] = CreateMockItemConfig(globalConfig)
            });

            itemFiber.AddSingleton(mockCategory);
            try
            {
                await Item_AddStack_Test.GrantTestItems(unit);
                itemComponent = itemRef;

                int[] stackCounts = itemComponent.Children.Values
                        .OfType<Item>()
                        .Where(item => item.ConfigId == 10001)
                        .Select(item => item.Count)
                        .OrderBy(count => count)
                        .ToArray();

                if (itemComponent.GetUsedSlotCount() != 3 || !stackCounts.SequenceEqual(new[] { 20, 50, 50 }))
                {
                    throw new Exception($"fiber item singleton not used, stacks: [{string.Join(",", stackCounts)}]");
                }
            }
            finally
            {
                itemFiber.RemoveSingleton<ItemConfigCategory>();
            }

            ItemConfig fallbackConfig = itemFiber.GetSingleton<ItemConfigCategory>().Get(10001);
            if (!object.ReferenceEquals(fallbackConfig, globalConfig))
            {
                throw new Exception("item config singleton did not fall back to global after remove");
            }

            return ErrorCode.ERR_Success;
        }

        private static ItemConfig CreateMockItemConfig(ItemConfig globalConfig)
        {
            Type itemConfigType = typeof(ItemConfig);
            Type[] clientServerSignature =
            {
                typeof(int), typeof(string), typeof(string), typeof(int), typeof(int), typeof(string), typeof(int), typeof(int), typeof(int)
            };

            if (itemConfigType.GetConstructor(clientServerSignature) != null)
            {
                string desc = itemConfigType.GetField("Desc")?.GetValue(globalConfig) as string ?? string.Empty;
                string icon = itemConfigType.GetField("Icon")?.GetValue(globalConfig) as string ?? string.Empty;
                return (ItemConfig)Activator.CreateInstance(itemConfigType,
                    10001, "MockFiberItem", desc, globalConfig.Type, 50, icon, globalConfig.Quality, globalConfig.UseType, globalConfig.Level);
            }

            return (ItemConfig)Activator.CreateInstance(itemConfigType,
                10001, "MockFiberItem", globalConfig.Type, 50, globalConfig.Quality, globalConfig.UseType, globalConfig.Level);
        }
    }
}
