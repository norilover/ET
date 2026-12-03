using System;
using MongoDB.Bson;

namespace ET.Server
{
    [FriendOf(typeof(MapWriterComponent))]
    [FriendOf(typeof(ItemComponent))]
    [FriendOf(typeof(QuestComponent))]
    public static class PlayerRecoveryHelper
    {
        public static M2C_CreateMyUnit CreateSnapshot(Unit unit)
        {
            M2C_CreateMyUnit message = M2C_CreateMyUnit.Create();
            message.Unit = UnitHelper.CreateUnitInfo(unit);
            if (unit.GetComponent<MapWriterComponent>() != null)
            {
                ItemComponent bag = unit.GetComponent<ItemComponent>();
                message.HasInventory = true;
                message.BagCapacity = bag.Capacity;
                ItemHelper.FillSnapshot(bag, message.BagItems);
            }
            return message;
        }

        public static string SelectSafeMap(MapConfigCategory maps, string savedMap, string defaultMap)
        {
            string fallback = null;
            foreach (MapConfig map in maps.GetAll().Values)
            {
                if (map.CopyType == CopyType.Copy || string.IsNullOrWhiteSpace(map.MapResName)) continue;
                if (map.Name == savedMap) return map.Name;
                if (map.Name == defaultMap) fallback = map.Name;
            }
            return fallback ?? throw new InvalidOperationException($"invalid default safe map: {defaultMap}");
        }

        public static async ETTask<string> LoadForEntry(Unit unit, string defaultMap, long sessionEpoch)
        {
            MapConfigCategory maps = unit.Fiber().GetSingleton<MapConfigCategory>();
            EntityRef<Unit> unitRef = unit;
            BsonDocument progress = await MapRoleProgressStore.BeginEntry(unit, sessionEpoch);
            unit = unitRef;
            if (unit == null) throw new InvalidOperationException("role disposed during recovery");
            string destination = SelectSafeMap(maps, progress.GetValue("SafeMap", "").AsString, defaultMap);
            unit.AddComponent<MapWriterComponent>().Token = progress["MapWriter"].AsInt64;
            ApplyConfirmedProgress(unit, progress);
            return destination;
        }

        public static async ETTask<bool> RefreshBinding(Unit unit, long epoch)
        {
            EntityRef<Unit> unitRef = unit;
            BsonDocument progress = await MapRoleProgressStore.ReadBinding(unit, epoch);
            unit = unitRef;
            if (unit == null || progress == null) return false;
            ApplyConfirmedProgress(unit, progress);
            return true;
        }

        private static void ApplyConfirmedProgress(Unit unit, BsonDocument progress)
        {
            if (progress.TryGetValue("Bag", out BsonValue bag))
            {
                InventorySettlement.Restore(unit, bag.AsBsonBinaryData.Bytes, progress["BagRevision"].ToInt64(), false);
            }
            QuestComponent quests = unit.GetComponent<QuestComponent>();
            if (progress.TryGetValue("FinishedQuests", out BsonValue completed))
            {
                foreach (BsonValue quest in completed.AsBsonArray)
                {
                    int questId = quest.AsInt32;
                    if (quests.GetQuest(questId) != null) quests.RemoveQuest(questId);
                    quests.FinishedQuests.Add(questId);
                }
            }
        }

        public static async ETTask<bool> TryRetireExpiredMap(Scene root, long roleId, long epoch, ActorId oldActor)
        {
            if (oldActor == default || epoch <= 0) return false;
            EntityRef<LocationProxyComponent> locationRef = root.GetComponent<LocationProxyComponent>();
            if (!await MapRoleProgressStore.RetireExpiredWriter(root, roleId, epoch, oldActor)) return false;
            LocationProxyComponent location = locationRef;
            if (location == null) return false;
            long token = await location.LockWithToken(LocationType.Unit, roleId, oldActor);
            location = locationRef;
            if (location == null || token == 0) return false;
            await location.UnLock(LocationType.Unit, roleId, oldActor, default, token);
            return true;
        }

        public static async ETTask ActivateMap(Unit unit)
        {
            Scene root = unit.Root();
            MapConfig config = root.Fiber().GetSingleton<MapConfigCategory>().GetByName(root.Name.GetSceneConfigName());
            await MapRoleProgressStore.Activate(unit, config.CopyType == CopyType.Copy ? null : config.Name);
        }
    }
}