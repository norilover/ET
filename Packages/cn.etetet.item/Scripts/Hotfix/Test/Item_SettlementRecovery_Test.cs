using System;
using System.Collections.Generic;
using ET.Server;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Test
{
    [FriendOf(typeof(Item))]
    [FriendOf(typeof(ItemComponent))]
    [FriendOf(typeof(MapWriterComponent))]
    [FriendOf(typeof(UnitGateInfoComponent))]
    public class Item_SettlementRecovery_Test : ATestHandler
    {
        public override async ETTask<int> Handle(TestContext context)
        {
            await using TestFiberScope scope = await TestFiberScope.Create(context.Fiber, SceneType.TestEmpty, nameof(Item_SettlementRecovery_Test));
            Fiber fiber = scope.TestFiber;
            Scene scene = fiber.Root;
            scene.AddComponent<TimerComponent>();
            scene.AddComponent<CoroutineLockComponent>();
            scene.AddComponent<DBManagerComponent>();
            scene.GetComponent<TestFiberDatabaseCleanupComponent>().RegisterLogicalDbName(nameof(Item_SettlementRecovery_Test));
            long roleId = IdGenerater.Instance.GenerateId();
            Unit unit = scene.AddComponent<UnitComponent>().AddChildWithId<Unit, int>(roleId, 1);
            // No client is needed. This test observes committed role and inventory state.
            unit.UnitType = UnitType.Monster;
            unit.AddComponent<ItemComponent>();
            unit.AddComponent<MapWriterComponent>().Token = 77;
            unit.AddComponent<UnitGateInfoComponent>().SessionEpoch = 1;
            EntityRef<Unit> unitRef = unit;
            const int configId = 10001;
            ItemConfig config = CreateItemConfig(configId);
            fiber.AddSingleton(new ItemConfigCategory(new Dictionary<int, ItemConfig> { [configId] = config }));
            var rows = MapRoleProgressStore.Collection(scene);
            BsonDocument hello = await rows.Database.RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1));
            if (!hello.Contains("setName") && hello.GetValue("msg", "").AsString != "isdbgrid")
            {
                Log.Console("Skipped Item_SettlementRecovery_Test: Mongo replica set required");
                return ErrorCode.ERR_Success;
            }
            var identity = new BsonDocument("RoleId", roleId);
            await rows.InsertOneAsync(new BsonDocument
            {
                { "_id", Guid.NewGuid().ToString("N") }, { "RoleId", roleId }, { "Epoch", 1L }, { "MapWriter", 77L },
                { "Active", true }, { "Until", new BsonDateTime(DateTime.UtcNow.AddHours(1)) }
            });

            unit = unitRef;
            if (await InventorySettlement.Grant(unit, 101, configId, 8) != ErrorCode.ERR_Success) return 1;
            unit = unitRef;
            if (await InventorySettlement.Grant(unit, 101, configId, 8) != ErrorCode.ERR_Success) return 2;
            unit = unitRef;
            if (await InventorySettlement.Grant(unit, 101, configId, 9) != ErrorCode.ERR_ItemOperationConflict) return 3;
            unit = unitRef;
            if (unit.GetComponent<ItemComponent>().GetItemCount(configId) != 8) return 4;
            int spent = await InventorySettlement.Apply(unit, 102, false, "test/spend/3", bag =>
                    ItemHelper.RemoveItem(bag, configId, 3, ItemChangeReason.UseItem) ? ErrorCode.ERR_Success : ErrorCode.ERR_ItemUseFailed);
            if (spent != ErrorCode.ERR_Success) return 5;

            BsonDocument saved = await rows.Find(identity).FirstOrDefaultAsync();
            unit = unitRef;
            unit.RemoveComponent<ItemComponent>();
            unit.AddComponent<ItemComponent>();
            InventorySettlement.Restore(unit, saved["Bag"].AsBsonBinaryData.Bytes, saved["BagRevision"].ToInt64(), false);
            if (unit.GetComponent<ItemComponent>().GetItemCount(configId) != 5) return 6;
            await rows.UpdateOneAsync(identity, new BsonDocument("$set", new BsonDocument("MapWriter", 78L)));
            unit = unitRef;
            try
            {
                await InventorySettlement.Grant(unit, 103, configId, 1);
                return 7;
            }
            catch (InvalidOperationException)
            {
                return ErrorCode.ERR_Success;
            }
        }

        private static ItemConfig CreateItemConfig(int id)
        {
            // Luban's client/server mode includes description and icon; server-only mode omits them.
            var combinedSignature = new[] { typeof(int), typeof(string), typeof(string), typeof(int), typeof(int),
                typeof(string), typeof(int), typeof(int), typeof(int) };
            if (typeof(ItemConfig).GetConstructor(combinedSignature) != null)
            {
                return (ItemConfig)Activator.CreateInstance(typeof(ItemConfig), id, "Test", "", 1, 50, "", 1, 1, 1);
            }
            return (ItemConfig)Activator.CreateInstance(typeof(ItemConfig), id, "Test", 1, 50, 1, 1, 1);
        }
    }
}