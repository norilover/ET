using System;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Server
{
    public static class DurableTransfer
    {
        public static async ETTask<long> Reserve(Unit unit, long id, string mapName, long requested)
        {
            long lease = unit.Root().GetComponent<MapInstanceLeaseComponent>()?.LeaseId ?? 0;
            var writer = unit.GetComponent<MapWriterComponent>();
            if (writer.PendingMove != 0) throw new RpcException(ErrorCode.ERR_Cancel, "A transfer is already prepared");
            BsonDocument pending = new()
            {
                { "Id", id }, { "Epoch", unit.GetComponent<UnitGateInfoComponent>().SessionEpoch },
                { "Writer", writer.Token }, { "SourceLease", lease }, { "Map", mapName }, { "Requested", requested }
            };
            // Supersede an unprepared reservation if its sender crashed before it reached the allocator.
            // The old sender cannot create Move after this write because prepare compares the reservation id.
            var owner = MapRoleProgressStore.WriterFilter(unit).Add("Move", new BsonDocument("$exists", false));
            // Derive membership from the already published source when upgrading a legacy role.
            var same = new BsonArray();
            foreach (var field in pending)
            {
                // Staging units are replaced on an initial-entry retry; their local writer changes but the map intent does not.
                if (field.Name != "Id" && field.Name != "Epoch" && (field.Name != "Writer" || lease != 0))
                    same.Add(new BsonDocument("$eq", new BsonArray { "$PendingAdmission." + field.Name, new BsonDocument("$literal", field.Value) }));
            }
            var intent = new BsonDocument("$mergeObjects", new BsonArray { new BsonDocument("$literal", pending),
                    new BsonDocument("Id", new BsonDocument("$cond", new BsonArray { new BsonDocument("$and", same),
                            "$PendingAdmission.Id", id })) });
            PipelineDefinition<BsonDocument, BsonDocument> pipeline = new[]
            {
                new BsonDocument("$set", new BsonDocument("PendingAdmission", intent)
                        .Add("MapMembership", new BsonDocument("$ifNull", new BsonArray { "$MapMembership", lease })))
            };
            BsonDocument result = await GateSessionOwnership.Collection(unit.Root()).FindOneAndUpdateAsync(owner,
                    Builders<BsonDocument>.Update.Pipeline(pipeline), new FindOneAndUpdateOptions<BsonDocument>
                    {
                        ReturnDocument = ReturnDocument.After, Projection = Builders<BsonDocument>.Projection.Include("PendingAdmission.Id")
                    });
            if (result == null) throw new RpcException(ErrorCode.ERR_Cancel, "Another map admission or role writer owns this reservation");
            return result["PendingAdmission"]["Id"].ToInt64();
        }

        public static async ETTask CancelReservation(IMongoCollection<BsonDocument> roles, long roleId, long id)
        {
            var filter = new BsonDocument("RoleId", roleId).Add("PendingAdmission.Id", id)
                    .Add("Move", new BsonDocument("$exists", false));
            await roles.UpdateOneAsync(filter, new BsonDocument("$unset", new BsonDocument("PendingAdmission", 1)));
        }

        public static async ETTask Run(Unit unit, ActorId map, bool changeScene, long moveId)
        {
            MapWriterComponent writer = unit.GetComponent<MapWriterComponent>();
            if (writer.PendingMove != 0 || !MapInstanceLeaseHelper.CanServe(unit.Root()))
                throw new RpcException(ErrorCode.ERR_Cancel, "Role already moving or map lease expired");
            if (map == unit.Root().GetActorId()) return;
            long id = unit.Id;
            long epoch = unit.GetComponent<UnitGateInfoComponent>().SessionEpoch;
            long oldWriter = writer.Token;
            ActorId source = unit.GetActorId();
            Scene root = unit.Root();
            EntityRef<Scene> rootRef = root;
            EntityRef<Unit> unitRef = unit;
            EntityRef<MapWriterComponent> writerRef = writer;
            writer.PendingMove = moveId;
            bool staging = root.Name.GetSceneConfigName() == "GateMap";
            var roles = GateSessionOwnership.Collection(root);
            try
            {
                unit.GetComponent<MoveComponent>()?.Stop(false);
                M2M_UnitTransferRequest transfer = M2M_UnitTransferRequest.Create();
                transfer.MoveId = moveId;
                transfer.RoleId = id;
                transfer.OldActorId = source;
                transfer.ChangeScene = changeScene;
                unit.BeginInit();
                transfer.UnitBytes = unit.ToBson();
                BsonArray components = new();
                foreach (Entity component in unit.Components.Values)
                {
                    if (component is not ITransfer) continue;
                    component.BeginInit();
                    byte[] bytes = component.ToBson();
                    transfer.EntityBytes.Add(bytes);
                    components.Add(new BsonBinaryData(bytes));
                }
                BsonDocument move = new()
                {
                    { "Id", moveId }, { "Source", source.ToString() }, { "Target", map.ToString() }, { "Destination", "" },
                    { "Staging", staging }, { "SourceLease", root.GetComponent<MapInstanceLeaseComponent>()?.LeaseId ?? 0L }, { "Epoch", epoch }, { "SourceId", source.ToBsonDocument() }, { "Unit", new BsonBinaryData(transfer.UnitBytes) }, { "Components", components }
                };
                BsonDocument sourceOwner = MapRoleProgressStore.WriterFilter(unit)
                        .Add("MapActor", staging ? "" : source.ToString()).Add("PendingAdmission.Id", moveId).Add("Move", new BsonDocument("$exists", false));
                var prepared = await roles.UpdateOneAsync(sourceOwner, new BsonDocument("$set", new BsonDocument("Move", move)));
                if (prepared.MatchedCount != 1) throw new RpcException(ErrorCode.ERR_Cancel, "Source is no longer the map writer");

                unit = unitRef;
                if (unit == null) throw new RpcException(ErrorCode.ERR_Cancel, "Source disappeared before transfer");
                unit.RemoveComponent<AOIEntity>();
                root = rootRef;
                var accepted = (M2M_UnitTransferResponse)await root.GetComponent<MessageSender>().Call(map, transfer);
                if (accepted.Error != ErrorCode.ERR_Success) throw new RpcException(accepted.Error, accepted.Message);
                root = rootRef;
                Location2Map_ResolveMove done = await Resolve(root, id, epoch, moveId, false);
                root = rootRef;
                M2M_ActivateMove activate = M2M_ActivateMove.Create();
                activate.MoveId = moveId;
                var activated = await root.GetComponent<MessageSender>().Call(done.Actor, activate);
                if (activated.Error != ErrorCode.ERR_Success)
                    throw new RpcException(activated.Error, activated.Message);
                unit = unitRef;
                if (unit != null) unit.GetParent<UnitComponent>().Remove(id);
            }
            catch
            {
                root = rootRef;
                // Unknown writes stay frozen. A new login drives the same resolution with its current epoch.
                if (root != null)
                {
                    try
                    {
                        Location2Map_ResolveMove result = await Resolve(root, id, epoch, moveId, true);
                        unit = unitRef;
                        writer = writerRef;
                        if (result.Committed)
                        {
                            root = rootRef;
                            M2M_ActivateMove activate = M2M_ActivateMove.Create();
                            activate.MoveId = moveId;
                            var activated = await root.GetComponent<MessageSender>().Call(result.Actor, activate);
                            unit = unitRef;
                            if (unit != null) unit.GetParent<UnitComponent>().Remove(id);
                            if (activated.Error == ErrorCode.ERR_Success) return;
                        }
                        else if (writer != null)
                        {
                            writer.PendingMove = 0;
                            if (unit != null && unit.GetComponent<AOIEntity>() == null) unit.AddComponent<AOIEntity>();
                        }
                    }
                    catch (Exception reconciliation)
                    {
                        Log.Warning($"transfer awaiting recovery role={id} move={moveId}: {reconciliation.Message}");
                        // Fence a delayed prepare before thawing: a read of an empty journal alone is insufficient.
                        var unchanged = GateSessionOwnership.ActiveRoleFilter(id, epoch).Add("MapWriter", oldWriter)
                                .Add("MapActor", staging ? "" : source.ToString()).Add("Move", new BsonDocument("$exists", false));
                        long restoredToken = staging ? 0L : IdGenerater.Instance.GenerateId();
                        var fields = new BsonDocument("MapWriter", restoredToken);
                        if (staging) fields.Add("EntryEpoch", 0L);
                        var retired = await roles.UpdateOneAsync(unchanged, new BsonDocument("$set", fields));
                        writer = writerRef;
                        unit = unitRef;
                        if (retired.MatchedCount == 1 && writer != null && writer.PendingMove == moveId)
                        {
                            writer.Token = restoredToken;
                            writer.PendingMove = 0;
                            if (unit.GetComponent<AOIEntity>() == null) unit.AddComponent<AOIEntity>();
                        }
                    }
                }
                throw;
            }
        }

        private static async ETTask<Location2Map_ResolveMove> Resolve(Scene root, long roleId, long epoch, long moveId, bool cancel)
        {
            Map2Location_ResolveMove resolve = Map2Location_ResolveMove.Create();
            resolve.RoleId = roleId;
            resolve.SessionEpoch = epoch;
            resolve.MoveId = moveId;
            resolve.CancelPrepared = cancel;
            var result = (Location2Map_ResolveMove)await root.GetComponent<LocationProxyComponent>().CallPrimaryWithRetry(roleId, resolve);
            if (result.Error != ErrorCode.ERR_Success)
                throw new RpcException(result.Error, result.Message);
            return result;
        }
    }
}
