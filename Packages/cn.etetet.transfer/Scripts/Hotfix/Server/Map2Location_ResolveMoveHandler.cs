using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using System;

namespace ET.Server
{
    [MessageHandler(SceneType.Location)]
    public class Map2Location_ResolveMoveHandler : MessageHandler<Scene, Map2Location_ResolveMove, Location2Map_ResolveMove>
    {
        protected override async ETTask Run(Scene scene, Map2Location_ResolveMove request, Location2Map_ResolveMove response)
        {
            await Resolve(scene, request, response);
        }

        public static async ETTask Resolve(Scene scene, Map2Location_ResolveMove request, Location2Map_ResolveMove response)
        {
            LocationComponent location = scene.GetComponent<LocationComponent>();
            if (!location.EnsurePrimary(response)) return;
            EntityRef<LocationComponent> locationRef = location;
            EntityRef<Scene> sceneRef = scene;
            var roles = GateSessionOwnership.Collection(scene);
            bool maintenance = request.ReconcileAbandoned;
            if (maintenance && request.MoveId == 0)
                throw new RpcException(ErrorCode.ERR_Cancel, "An exact transfer id is required for reconciliation");
            var owner = maintenance ? new BsonDocument("RoleId", request.RoleId)
                    : GateSessionOwnership.ActiveRoleFilter(request.RoleId, request.SessionEpoch);
            BsonDocument row = await roles.Find(owner).FirstOrDefaultAsync();
            if (row == null) throw new RpcException(ErrorCode.ERR_Cancel, "Gate session changed during transfer");
            if (!row.TryGetValue("Move", out BsonValue value))
            {
                if (!maintenance && row.TryGetValue("PendingAdmission", out BsonValue reservation)
                        && reservation["Epoch"].AsInt64 != request.SessionEpoch
                        && reservation.AsBsonDocument.GetValue("SourceLease", 0L).ToInt64() != 0)
                {
                    await DurableTransfer.CancelReservation(roles, request.RoleId, reservation["Id"].AsInt64);
                }
                if (request.MoveId != 0 && row.GetValue("LastMove", 0L).AsInt64 != request.MoveId)
                    throw new RpcException(ErrorCode.ERR_Cancel, "Unknown transfer operation");
                response.MoveId = row.GetValue("LastMove", 0L).AsInt64;
                response.Committed = row.GetValue("LastMoveCommitted", false).AsBoolean;
                if (response.Committed)
                {
                    response.Actor = BsonSerializer.Deserialize<ActorId>(row["LastMoveDestination"].AsBsonDocument);
                    response.Source = BsonSerializer.Deserialize<ActorId>(row["LastMoveSource"].AsBsonDocument);
                }
                return;
            }

            BsonDocument move = value.AsBsonDocument;
            long moveId = move["Id"].AsInt64;
            if (request.MoveId != 0 && request.MoveId != moveId)
                throw new RpcException(ErrorCode.ERR_Cancel, "Another transfer owns this role");
            string destination = move["Destination"].AsString;
            bool committed = destination.Length != 0;
            if (!committed && maintenance)
            {
                // A live source may still finish preparing its destination. Only an irrevocably lost
                // source lease or the original Gate epoch losing authority permits cancellation.
                long originalEpoch = move.GetValue("Epoch", row["Epoch"]).AsInt64;
                var originalGate = GateSessionOwnership.ActiveRoleFilter(request.RoleId, originalEpoch);
                if (await roles.Find(originalGate).FirstOrDefaultAsync() != null)
                {
                    long sourceLease = move.GetValue("SourceLease", 0L).AsInt64;
                    scene = sceneRef;
                    if (sourceLease == 0 || !await MapInstanceLeaseHelper.HasExpired(scene, sourceLease))
                        throw new RpcException(ErrorCode.ERR_LocationGetRetry, "Source of prepared transfer is still authoritative");
                }
                else
                {
                    // A majority snapshot may predate a renewal. Verify loss of the original Gate
                    // again on the actual role write in the route transaction.
                    owner.Add("$or", new BsonArray
                    {
                        new BsonDocument("Epoch", new BsonDocument("$ne", originalEpoch)),
                        new BsonDocument("Active", new BsonDocument("$ne", true)),
                        new BsonDocument("$expr", new BsonDocument("$lte", new BsonArray { "$Until", "$$NOW" }))
                    });
                }
            }
            else if (!committed && !request.CancelPrepared)
            {
                throw new RpcException(ErrorCode.ERR_Cancel, "Map destination has not claimed the transfer");
            }

            ActorId source = BsonSerializer.Deserialize<ActorId>(move["SourceId"].AsBsonDocument);
            bool staging = move["Staging"].AsBoolean;
            ActorId expected = staging ? default : source;
            ActorId next = committed ? BsonSerializer.Deserialize<ActorId>(move["DestinationId"].AsBsonDocument) : expected;
            BsonDocument fields = new() { { "LastMove", moveId }, { "LastMoveCommitted", committed }, { "LastMoveSource", move["SourceId"] }, { "LastMoveDestination", move.GetValue("DestinationId", BsonNull.Value) } };
            if (committed) fields.Add("MapMembership", row.GetValue("MapLease", 0L));
            if (committed && move.TryGetValue("SafeMap", out BsonValue safeMap))
            {
                fields.Add("SafeMap", safeMap);
            }
            if (!committed && staging)
            {
                fields.Add("MapWriter", 0L).Add("EntryEpoch", 0L).Add("MapActor", "").Add("MapLease", 0L).Add("MapMembership", 0L);
            }
            var filter = owner.Add("Move.Id", moveId).Add("Move.Destination", destination);
            var change = new BsonDocument("$set", fields).Add("$unset", new BsonDocument("Move", 1).Add("PendingAdmission", 1));
            location = locationRef;
            await location.CommitRoute(LocationType.Unit, request.RoleId, expected, next, async (transaction, token) =>
            {
                var result = await roles.UpdateOneAsync(transaction, filter, change, cancellationToken: token);
                if (result.MatchedCount != 1)
                    throw new RpcException(ErrorCode.ERR_Cancel, "Transfer changed before route publication");
            });
            response.MoveId = moveId;
            response.Source = source;
            response.Actor = next;
            response.Committed = committed;
        }
    }
}
