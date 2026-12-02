using System;
using System.IO;
using System.Linq;
using System.Text;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Servers;

namespace ET.Server
{
    public static class RoleJournalStoreSystem
    {
        private const int Format = 1;
        private const int HeadReadTimeoutSeconds = 5;
        // 给 MongoDB 的 16 MiB 文档上限预留字段、回执和命令开销。
        private const int MaxPayloadBytes = 15 * 1024 * 1024;
        private const int MaxTailEntries = 64;
        private const int MaxTextBytes = 4096;
        private const int ArrayEntryOverhead = 16;

        /// <summary>只有比最近一次登录更大的入场编号可以开启新代次；重复投递同一登录也不能发行第二位写入者。</summary>
        public static async ETTask<RoleJournalView> Open(this RoleJournalStore store, long roleId, long admission, BsonDocument initialState)
        {
            if (roleId == 0) throw new ArgumentOutOfRangeException(nameof(roleId));
            if (admission <= 0) throw new ArgumentOutOfRangeException(nameof(admission));
            ValidateFields(initialState, false);
            int bytes = initialState.ToBson().Length;
            CheckCapacity(bytes);
            var u = Builders<BsonDocument>.Update;
            var initialize = u.Combine(
                u.SetOnInsert("Format", Format), u.SetOnInsert("Version", 0L), u.SetOnInsert("SnapshotVersion", 0L),
                u.SetOnInsert("Snapshot", initialState), u.SetOnInsert("Tail", new BsonArray()),
                u.SetOnInsert("TailCount", 0), u.SetOnInsert("BodyBytes", bytes),
                u.SetOnInsert("LastOperationEpoch", 0L), u.SetOnInsert("LastOperationId", ""),
                u.SetOnInsert("LastIntent", ""), u.Set("Admission", admission), u.Inc("Epoch", 1L));
            var f = Builders<BsonDocument>.Filter;
            var allowed = Role(roleId) & f.Eq("Format", Format) & f.Lt("Admission", admission);
            var options = new FindOneAndUpdateOptions<BsonDocument> { IsUpsert = true, ReturnDocument = ReturnDocument.After };
            BsonDocument document;
            try
            {
                document = await store.Collection.FindOneAndUpdateAsync(allowed, initialize, options);
            }
            catch (MongoException ex) when (IsDuplicateKey(ex))
            {
                // 另一个请求已创建该 _id。只允许更大的 admission 在原文档上换代。
                options.IsUpsert = false;
                document = await store.Collection.FindOneAndUpdateAsync(allowed, initialize, options);
                if (document == null)
                    throw new InvalidOperationException($"Role {roleId}: admission {admission} is obsolete or incompatible.", ex);
            }
            return Restore(document);
        }

        private static bool IsDuplicateKey(MongoException ex)
        {
            return (ex is MongoCommandException command && command.Code == 11000) ||
                   (ex is MongoWriteException write && write.WriteError?.Category == ServerErrorCategory.DuplicateKey);
        }

        /// <summary>只有匹配 expectedEpoch 的持有者才能交接。返回的状态包括旧代次在交接前成功的所有提交。</summary>
        public static async ETTask<RoleJournalView> AdvanceEpoch(this RoleJournalStore store, long roleId, long expectedEpoch)
        {
            if (expectedEpoch <= 0 || expectedEpoch == long.MaxValue) throw new ArgumentOutOfRangeException(nameof(expectedEpoch));
            var filter = Owner(roleId, expectedEpoch);
            var options = new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After };
            var document = await store.Collection.FindOneAndUpdateAsync(filter, Builders<BsonDocument>.Update.Inc("Epoch", 1L), options);
            if (document == null) throw new InvalidOperationException($"Role {roleId}: writer epoch {expectedEpoch} is obsolete.");
            return Restore(document);
        }

        /// <summary>对单个角色验证当前写入者与版本。副本集使用线性一致读，独立部署只读取唯一节点。</summary>
        public static async ETTask VerifyHead(this RoleJournalStore store, long roleId, long epoch, long version)
        {
            if (epoch <= 0) throw new ArgumentOutOfRangeException(nameof(epoch));
            if (version < 0) throw new ArgumentOutOfRangeException(nameof(version));
            var filter = Owner(roleId, epoch) & Builders<BsonDocument>.Filter.Eq("Version", version);
            var options = new FindOptions<BsonDocument, BsonDocument>
            {
                Projection = new BsonDocument("_id", 1),
                Limit = 1,
                MaxTime = TimeSpan.FromSeconds(HeadReadTimeoutSeconds)
            };
            var primary = ReadPrimary(store, verifyHead: true);
            using var cursor = await primary.FindAsync(filter, options);
            if (await cursor.FirstOrDefaultAsync() == null)
                throw new InvalidOperationException($"Role {roleId}: epoch {epoch} or version {version} is obsolete.");
        }

        public static async ETTask<RoleJournalView> Load(this RoleJournalStore store, long roleId)
        {
            var document = await ReadPrimary(store).Find(Role(roleId)).FirstOrDefaultAsync();
            if (document == null) throw new InvalidOperationException($"Role {roleId}: journal does not exist.");
            return Restore(document);
        }

        /// <summary>
        /// changes 中每个键保存最终值，BsonNull 删除该键。重试必须沿用原代次、预期版本、操作编号及意图。
        /// 网络或写入确认异常时，调用者须暂停资产访问，通过相同参数重试或 AdvanceEpoch 后核对回执。
        /// </summary>
        public static async ETTask<long> Commit(this RoleJournalStore store, long roleId, long epoch, long expectedVersion,
                string operationId, string intent, BsonDocument changes)
        {
            if (epoch <= 0) throw new ArgumentOutOfRangeException(nameof(epoch));
            if (expectedVersion < 0) throw new ArgumentOutOfRangeException(nameof(expectedVersion));
            ValidateText(operationId, nameof(operationId));
            ValidateText(intent, nameof(intent));
            ValidateFields(changes, true);
            long next = checked(expectedVersion + 1);
            var entry = new BsonDocument
            {
                { "Version", next }, { "Epoch", epoch }, { "Id", operationId }, { "Intent", intent },
                { "Changes", changes.DeepClone().AsBsonDocument }
            };
            int bytes = checked(entry.ToBson().Length + ArrayEntryOverhead);
            CheckCapacity(bytes);
            var f = Builders<BsonDocument>.Filter;
            var u = Builders<BsonDocument>.Update;
            var position = Owner(roleId, epoch) & f.Eq("Version", expectedVersion) & f.Ne("LastOperationId", operationId);
            var canAppend = position & f.Lt("TailCount", MaxTailEntries) & f.Lte("BodyBytes", MaxPayloadBytes - bytes);
            var append = u.Combine(u.Push("Tail", entry), u.Inc("TailCount", 1), u.Inc("BodyBytes", bytes),
                u.Set("Version", next), u.Set("LastOperationEpoch", epoch), u.Set("LastOperationId", operationId), u.Set("LastIntent", intent));

            // 正常路径只传输一条日志，既不回读角色也不重写快照。
            var written = await store.Collection.UpdateOneAsync(canAppend, append);
            if (written.MatchedCount == 1) return next;

            var current = await ReadPrimary(store).Find(Role(roleId)).FirstOrDefaultAsync();
            if (current == null) throw new InvalidOperationException($"Role {roleId}: journal does not exist.");
            var view = Restore(current);
            if (view.Epoch != epoch) throw new InvalidOperationException($"Role {roleId}: writer epoch {epoch} is obsolete.");
            if (view.Version == next && view.LastOperationEpoch == epoch && view.LastOperationId == operationId && view.LastIntent == intent)
                return next;
            if (view.LastOperationId == operationId)
                throw new InvalidOperationException($"Role {roleId}: operation id was reused with a different version or intent.");
            if (view.Version != expectedVersion)
                throw new InvalidOperationException($"Role {roleId}: expected version {expectedVersion}, found {view.Version}.");

            // 超过条数/字节阈值时，把当前快照、完整尾部以及本笔变更合并。整份替换与清尾是同一个 CAS。
            // 即使旧快照 + 新日志无法同时装入文档，只要最终快照可存，仍可正常提交。
            Apply(view.State, entry["Changes"].AsBsonDocument);
            var fold = SnapshotUpdate(view.State, next);
            var compactCommit = u.Combine(fold, u.Set("Version", next), u.Set("LastOperationEpoch", epoch),
                u.Set("LastOperationId", operationId), u.Set("LastIntent", intent));
            written = await store.Collection.UpdateOneAsync(position, compactCommit);
            if (written.MatchedCount == 1) return next;

            // 同一请求可以并发到达；压缩与普通追加遵循相同的回执判定。
            view = await store.Load(roleId);
            if (view.Epoch == epoch && view.Version == next && view.LastOperationEpoch == epoch &&
                view.LastOperationId == operationId && view.LastIntent == intent) return next;
            throw new InvalidOperationException($"Role {roleId}: version or owner changed during snapshot commit.");
        }

        /// <summary>仅压缩所读版本。并发追加/接管会使本次 CAS 失效，尾部保留给下一次压缩。</summary>
        public static async ETTask Compact(this RoleJournalStore store, long roleId, long epoch)
        {
            var current = await ReadPrimary(store).Find(Owner(roleId, epoch)).FirstOrDefaultAsync();
            if (current == null) throw new InvalidOperationException($"Role {roleId}: writer epoch {epoch} is obsolete.");
            var view = Restore(current);
            if (current["SnapshotVersion"].AsInt64 == view.Version) return;
            var filter = Owner(roleId, epoch) & Builders<BsonDocument>.Filter.Eq("Version", view.Version);
            await store.Collection.UpdateOneAsync(filter, SnapshotUpdate(view.State, view.Version));
        }

        private static UpdateDefinition<BsonDocument> SnapshotUpdate(BsonDocument state, long version)
        {
            int bytes = state.ToBson().Length;
            CheckCapacity(bytes);
            var u = Builders<BsonDocument>.Update;
            return u.Combine(u.Set("Snapshot", state), u.Set("SnapshotVersion", version), u.Set("Tail", new BsonArray()),
                u.Set("TailCount", 0), u.Set("BodyBytes", bytes));
        }

        private static IMongoCollection<BsonDocument> ReadPrimary(RoleJournalStore store, bool verifyHead = false)
        {
            var collection = store.Collection;
            var topology = collection.Database.Client.Cluster.Description;
            // 直接连接某个副本集成员不等于独立部署。未知、未发现、分片及副本集拓扑仍使用强读。
            bool standalone = topology.Type == ClusterType.Standalone &&
                topology.Servers.Count() == 1 && topology.Servers.First().Type == ServerType.Standalone;
            // 单机没有复制成员或主从切换：只读取唯一节点；写仍要求该节点的 journal 确认。
            var concern = standalone ? ReadConcern.Local : verifyHead ? ReadConcern.Linearizable : ReadConcern.Majority;
            return collection.WithReadPreference(ReadPreference.Primary).WithReadConcern(concern);
        }

        private static FilterDefinition<BsonDocument> Role(long roleId)
        {
            return Builders<BsonDocument>.Filter.Eq("_id", roleId);
        }

        private static FilterDefinition<BsonDocument> Owner(long roleId, long epoch)
        {
            var f = Builders<BsonDocument>.Filter;
            return Role(roleId) & f.Eq("Format", Format) & f.Eq("Epoch", epoch);
        }

        private static RoleJournalView Restore(BsonDocument document)
        {
            if (document["Format"].AsInt32 != Format) throw new InvalidDataException("Unsupported role journal format.");
            var head = new RoleJournalView
            {
                Epoch = document["Epoch"].AsInt64,
                Version = document["Version"].AsInt64,
                State = document["Snapshot"].DeepClone().AsBsonDocument,
                LastOperationEpoch = document["LastOperationEpoch"].AsInt64,
                LastOperationId = document["LastOperationId"].AsString,
                LastIntent = document["LastIntent"].AsString
            };
            long version = document["SnapshotVersion"].AsInt64;
            var tail = document["Tail"].AsBsonArray;
            if (version < 0 || head.Epoch <= 0 || tail.Count != document["TailCount"].AsInt32)
                throw new InvalidDataException("Invalid role journal header.");
            foreach (var value in tail)
            {
                var entry = value.AsBsonDocument;
                if (entry["Version"].AsInt64 != checked(++version)) throw new InvalidDataException("Role journal version gap.");
                Apply(head.State, entry["Changes"].AsBsonDocument);
            }
            if (version != head.Version) throw new InvalidDataException("Incomplete role journal tail.");
            if (tail.Count > 0)
            {
                var last = tail[tail.Count - 1].AsBsonDocument;
                if (last["Epoch"].AsInt64 != head.LastOperationEpoch || last["Id"].AsString != head.LastOperationId ||
                    last["Intent"].AsString != head.LastIntent)
                    throw new InvalidDataException("Role journal receipt does not match its tail.");
            }
            return head;
        }

        private static void Apply(BsonDocument state, BsonDocument changes)
        {
            foreach (var field in changes)
            {
                if (field.Value.IsBsonNull) state.Remove(field.Name);
                else state[field.Name] = field.Value.DeepClone();
            }
        }

        private static void ValidateFields(BsonDocument fields, bool allowDelete)
        {
            if (fields == null) throw new ArgumentNullException(nameof(fields));
            foreach (var field in fields)
            {
                if (field.Name.Length == 0 || field.Name[0] == '$' || field.Name.Contains(".") || field.Name.IndexOf('\0') >= 0)
                    throw new ArgumentException("Journal fields must be flat BSON keys.", nameof(fields));
                if (!allowDelete && field.Value.IsBsonNull)
                    throw new ArgumentException("BsonNull denotes deletion and cannot be a snapshot value.", nameof(fields));
            }
        }

        public static bool IsValidOperationText(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && value.Length <= MaxTextBytes
                && Encoding.UTF8.GetByteCount(value) <= MaxTextBytes;
        }

        private static void ValidateText(string value, string name)
        {
            if (!IsValidOperationText(value))
                throw new ArgumentException($"Journal identifiers must occupy 1..{MaxTextBytes} UTF-8 bytes.", name);
        }

        private static void CheckCapacity(int bytes)
        {
            if (bytes > MaxPayloadBytes) throw new InvalidOperationException($"Role journal payload exceeds {MaxPayloadBytes} bytes.");
        }
    }
}
