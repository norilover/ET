using System;
using System.Collections.Generic;
using ET.Server;
using MongoDB.Bson;

namespace ET.Test
{
    public class Item_JournalRollback_Test : ATestHandler
    {
        private const int ItemId = 8123;
        private const string Intent = "test:grant:8123:3";

        public override async ETTask<int> Handle(TestContext context)
        {
            await using TestFiberScope scope = await TestFiberScope.Create(context.Fiber, SceneType.TestEmpty, nameof(Item_JournalRollback_Test));
            Fiber fiber = scope.TestFiber;
            Scene root = fiber.Root;
            root.AddComponent<TimerComponent>();
            DBManagerComponent dbManager = root.AddComponent<DBManagerComponent>();
            root.GetComponent<TestFiberDatabaseCleanupComponent>().RegisterLogicalDbName(nameof(Item_JournalRollback_Test));
            var store = new RoleJournalStore(dbManager.GetZoneDB(fiber.Zone).database);
            fiber.AddSingleton(new ItemConfigCategory(new Dictionary<int, ItemConfig> { [ItemId] = CreateItemConfig() }));

            long roleId = IdGenerater.Instance.GenerateId();
            Unit unit = root.AddComponent<UnitComponent>().AddChild<Unit, int>(0);
            // 单独验证资产状态，无 Gate 或客户端通知目标。
            unit.UnitType = UnitType.Virtual;
            unit.AddComponent<ItemComponent>();
            EntityRef<Unit> unitRef = unit;
            ItemJournalExecutor.PrepareLogin(unit, roleId, 1);
            await ItemJournalExecutor.Adopt(unit);

            var initial = await Inspect(unitRef);
            var injected = new InvalidOperationException("Injected failure after the item was added.");
            int countAfterMutation = 0;
            try
            {
                await ItemJournalExecutor.Execute(unitRef, initial.Version, "abort", Intent, bag =>
                {
                    ItemHelper.AddItem(bag, ItemId, 3, ItemChangeReason.QuestReward);
                    countAfterMutation = bag.GetItemCount(ItemId);
                    throw injected;
                });
                return Fail(1, "mutation exception was swallowed");
            }
            catch (InvalidOperationException e) when (ReferenceEquals(e, injected))
            {
            }

            var rolledBack = await Inspect(unitRef);
            RoleJournalView stored = await store.Load(roleId);
            if (countAfterMutation != initial.Count + 3 ||
                rolledBack.Version != initial.Version || !rolledBack.State.Equals(initial.State) ||
                stored.Version != initial.Version || !stored.State.Equals(initial.State) || stored.LastOperationId == "abort")
            {
                return Fail(2, "failed mutation changed committed data or left an item in memory");
            }

            int executions = 0;
            int Grant(ItemComponent bag)
            {
                ++executions;
                ItemHelper.AddItem(bag, ItemId, 3, ItemChangeReason.QuestReward);
                return ErrorCode.ERR_Success;
            }

            var committed = await ItemJournalExecutor.Execute(unitRef, initial.Version, "grant", Intent, Grant);
            var replay = await ItemJournalExecutor.Execute(unitRef, initial.Version, "grant", Intent, Grant);
            if (committed.Error != ErrorCode.ERR_Success || replay.Error != ErrorCode.ERR_Success ||
                committed.Version != initial.Version + 1 || replay.Version != committed.Version || executions != 1)
            {
                return Fail(3, "retry executed the mutation twice or returned another version");
            }

            var conflict = await ItemJournalExecutor.Execute(unitRef, initial.Version, "grant", "test:other-intent", Grant);
            var stale = await ItemJournalExecutor.Execute(unitRef, initial.Version, "other-request", Intent, Grant);
            var final = await Inspect(unitRef);
            stored = await store.Load(roleId);
            if (conflict.Error != ErrorCode.ERR_ItemJournalConflict || stale.Error != ErrorCode.ERR_ItemJournalConflict ||
                executions != 1 || final.Count != initial.Count + 3 || final.Version != committed.Version ||
                stored.Version != final.Version || !stored.State.Equals(final.State) || stored.LastOperationId != "grant")
            {
                return Fail(4, "conflicting request changed the bag or its durable receipt");
            }
            return ErrorCode.ERR_Success;
        }

        private static async ETTask<(long Version, int Count, BsonDocument State)> Inspect(Unit unit)
        {
            (long Version, int Count, BsonDocument State) result = default;
            await ItemJournalExecutor.Read(unit, (bag, version) =>
            {
                result = (version, bag.GetItemCount(ItemId), ItemJournalCodec.Capture(bag));
            });
            return result;
        }

        private static ItemConfig CreateItemConfig()
        {
            // Server 和 ClientServer 导出的构造函数分别为 7、9 个参数。
            Type type = typeof(ItemConfig);
            object[] fields = type.GetField("Icon") == null
                ? new object[] { ItemId, "Test item", 0, 99, 0, 0, 1 }
                : new object[] { ItemId, "Test item", "", 0, 99, "", 0, 0, 1 };
            return (ItemConfig)Activator.CreateInstance(type, fields);
        }

        private static int Fail(int code, string reason)
        {
            Log.Console($"Item journal rollback test failed: {reason}");
            return code;
        }
    }
}
