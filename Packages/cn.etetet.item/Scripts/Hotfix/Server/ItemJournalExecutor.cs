using System;
using MongoDB.Bson;

namespace ET.Server
{
    public static class ItemJournalExecutor
    {
        private static RoleJournalStore Store(Unit unit, int zone)
        {
            DBComponent db = unit.Root().GetComponent<DBManagerComponent>().GetZoneDB(zone);
            return new RoleJournalStore(db.database);
        }

        // GateMap 是临时 Unit。只在目标地图就绪后提交首次登录的写入授权。
        public static void PrepareLogin(Unit unit, long roleId, long admission)
        {
            if (roleId == 0 || admission <= 0)
                throw new ArgumentOutOfRangeException(nameof(roleId), "角色身份或登录授权无效。");
            RoleJournalComponent journal = unit.AddComponent<RoleJournalComponent>();
            journal.RoleId = roleId;
            journal.Admission = admission;
            journal.StorageZone = unit.Root().Zone();
            journal.Leaving = true;
        }

        // 传送方在序列化前停止接收读写；释放协程锁后也不能再写。
        public static async ETTask FreezeForTransfer(Unit unit)
        {
            RoleJournalComponent journal = unit.GetComponent<RoleJournalComponent>();
            if (journal == null || journal.Epoch == 0) return;
            EntityRef<Unit> unitRef = unit;
            long queuedEpoch = journal.Epoch;
            var access = journal.Access;
            await access.WaitAsync();
            try
            {
                unit = unitRef;
                CheckQueuedOwner(unit, queuedEpoch);
                await EnsureReadable(unit);
                unit = unitRef;
                unit.GetComponent<RoleJournalComponent>().Leaving = true;
            }
            finally
            {
                access.Release();
            }
        }

        // 有条件接管，旧的传送请求不能挤掉已经取得更高代次的新地图。
        public static async ETTask Adopt(Unit unit)
        {
            RoleJournalComponent journal = unit.GetComponent<RoleJournalComponent>();
            if (journal == null) return;
            EntityRef<Unit> unitRef = unit;
            journal.RequiresRecovery = true;
            RoleJournalStore store = Store(unit, journal.StorageZone);
            RoleJournalView view;
            if (journal.Epoch == 0)
            {
                view = await store.Open(journal.RoleId, journal.Admission, ItemJournalCodec.Capture(unit.GetComponent<ItemComponent>()));
            }
            else
            {
                view = await store.AdvanceEpoch(journal.RoleId, journal.Epoch);
            }
            Restore(unitRef, view);
            unit = unitRef;
            unit.GetComponent<RoleJournalComponent>().Leaving = false;
        }

        private static void Restore(Unit unit, RoleJournalView view)
        {
            RoleJournalComponent journal = unit.GetComponent<RoleJournalComponent>();
            // 即使反序列化失败，后续恢复也要使用已经取得的新代次。
            journal.Epoch = view.Epoch;
            journal.RequiresRecovery = true;
            ItemJournalCodec.Restore(unit.GetComponent<ItemComponent>(), view.State);
            journal.Version = view.Version;
            journal.LastOperationId = view.LastOperationId;
            journal.LastIntent = view.LastIntent;
            journal.RequiresRecovery = false;
        }

        private static void CheckQueuedOwner(Unit unit, long queuedEpoch)
        {
            if (unit == null || unit.GetComponent<RoleJournalComponent>().Epoch != queuedEpoch)
                throw new InvalidOperationException("等待期间角色已释放或更换写入代次，请重新同步。");
        }

        private static async ETTask EnsureReadable(Unit unit)
        {
            RoleJournalComponent journal = unit.GetComponent<RoleJournalComponent>();
            if (journal.Leaving)
                throw new InvalidOperationException("角色正在迁移，不能访问旧地图的存档。");
            if (!journal.RequiresRecovery) return;

            // 同一角色文档上的条件换代与未决日志追加有确定的先后顺序。
            // 若追加先发生，恢复结果包含它；若换代先发生，迟到的追加将不再匹配。
            EntityRef<Unit> unitRef = unit;
            RoleJournalView view = await Store(unit, journal.StorageZone).AdvanceEpoch(journal.RoleId, journal.Epoch);
            Restore(unitRef, view);
        }

        public static async ETTask Read(Unit unit, Action<ItemComponent, long> read)
        {
            RoleJournalComponent journal = unit.GetComponent<RoleJournalComponent>();
            if (journal == null)
            {
                read(unit.GetComponent<ItemComponent>(), 0);
                return;
            }

            EntityRef<Unit> unitRef = unit;
            long queuedEpoch = journal.Epoch;
            var access = journal.Access;
            await access.WaitAsync();
            try
            {
                unit = unitRef;
                CheckQueuedOwner(unit, queuedEpoch);
                await EnsureReadable(unit);
                unit = unitRef;
                journal = unit.GetComponent<RoleJournalComponent>();
                await Store(unit, journal.StorageZone).VerifyHead(journal.RoleId, journal.Epoch, journal.Version);
                unit = unitRef;
                read(unit.GetComponent<ItemComponent>(), unit.GetComponent<RoleJournalComponent>().Version);
            }
            finally
            {
                access.Release();
            }
        }

        public static async ETTask<(int Error, long Version)> Execute(Unit unit, long expectedVersion,
            string operationId, string intent, Func<ItemComponent, int> mutate)
        {
            RoleJournalComponent journal = unit.GetComponent<RoleJournalComponent>();
            if (journal == null)
                return (mutate(unit.GetComponent<ItemComponent>()), 0);

            EntityRef<Unit> unitRef = unit;
            long queuedEpoch = journal.Epoch;
            var access = journal.Access;
            await access.WaitAsync();
            try
            {
                unit = unitRef;
                CheckQueuedOwner(unit, queuedEpoch);
                return await ExecuteLocked(unit, expectedVersion, operationId, intent, mutate);
            }
            finally
            {
                access.Release();
            }
        }

        private static async ETTask<(int Error, long Version)> ExecuteLocked(Unit unit, long expectedVersion,
            string operationId, string intent, Func<ItemComponent, int> mutate)
        {
            EntityRef<Unit> unitRef = unit;
            await EnsureReadable(unit);
            unit = unitRef;
            RoleJournalComponent journal = unit.GetComponent<RoleJournalComponent>();
            if (expectedVersion < 0 || !RoleJournalStoreSystem.IsValidOperationText(operationId)
                || !RoleJournalStoreSystem.IsValidOperationText(intent))
                return (ErrorCode.ERR_ItemJournalInvalidRequest, journal.Version);

            if (journal.LastOperationId == operationId || expectedVersion != journal.Version)
            {
                bool duplicate = journal.LastOperationId == operationId && journal.LastIntent == intent
                    && expectedVersion == journal.Version - 1;
                return (duplicate ? ErrorCode.ERR_Success : ErrorCode.ERR_ItemJournalConflict, journal.Version);
            }

            ItemComponent bag = unit.GetComponent<ItemComponent>();
            RoleJournalStore store = Store(unit, journal.StorageZone);
            ItemJournalCodec.Begin(bag);
            try
            {
                int error = mutate(bag);
                BsonDocument changes = ItemJournalCodec.Changes(bag);
                if (error != ErrorCode.ERR_Success)
                {
                    if (changes.ElementCount != 0)
                        throw new InvalidOperationException("背包业务在修改后返回拒绝，必须恢复已提交状态。");
                    ItemJournalCodec.End(bag, false);
                    return (error, journal.Version);
                }

                long version = await store.Commit(journal.RoleId, journal.Epoch, expectedVersion, operationId, intent, changes);
                unit = unitRef;
                journal = unit.GetComponent<RoleJournalComponent>();
                journal.Version = version;
                journal.LastOperationId = operationId;
                journal.LastIntent = intent;
                ItemJournalCodec.End(unit.GetComponent<ItemComponent>(), true);
                return (ErrorCode.ERR_Success, version);
            }
            catch
            {
                unit = unitRef;
                if (unit == null) throw;
                journal = unit.GetComponent<RoleJournalComponent>();
                journal.RequiresRecovery = true;
                ItemJournalCodec.End(unit.GetComponent<ItemComponent>(), false);
                await EnsureReadable(unit);
                unit = unitRef;
                journal = unit.GetComponent<RoleJournalComponent>();
                if (journal.LastOperationId == operationId && journal.LastIntent == intent
                    && expectedVersion == journal.Version - 1)
                    return (ErrorCode.ERR_Success, journal.Version);
                throw;
            }
        }
    }
}