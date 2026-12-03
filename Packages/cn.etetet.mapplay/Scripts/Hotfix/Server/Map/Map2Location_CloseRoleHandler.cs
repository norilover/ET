using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Server
{
    [MessageHandler(SceneType.Location)]
    public class Map2Location_CloseRoleHandler : MessageHandler<Scene, Map2Location_CloseRole, Location2Map_CloseRole>
    {
        protected override async ETTask Run(Scene scene, Map2Location_CloseRole request, Location2Map_CloseRole response)
        {
            var location = scene.GetComponent<LocationComponent>();
            if (!location.EnsurePrimary(response)) return;
            await Close(scene, request);
        }

        public static async ETTask Close(Scene scene, Map2Location_CloseRole request)
        {
            var location = scene.GetComponent<LocationComponent>();
            if (request.Writer == 0 || request.UnitActor == default)
                throw new RpcException(ErrorCode.ERR_Cancel, "Logout requires an active map writer");
            var rows = GateSessionOwnership.Collection(scene);
            string actor = request.UnitActor.ToString();
            EntityRef<LocationComponent> locationRef = location;
            long lease = request.ExpiredSessionMapLease;
            var owner = lease == 0
                    ? GateSessionOwnership.ActiveRoleFilter(request.RoleId, request.SessionEpoch)
                    : OfflineRoleCleanup.ExpiredFilter(lease).Add("RoleId", request.RoleId).Add("Epoch", request.SessionEpoch);
            var replay = new BsonDocument("RoleId", request.RoleId).Add("LastLogoutWriter", request.Writer)
                    .Add("LastLogoutActor", actor);
            if (await rows.Find(replay).FirstOrDefaultAsync() != null) return;
            owner.Add("MapWriter", request.Writer).Add("MapActor", actor).Add("Move", new BsonDocument("$exists", false));
            BsonDocument fields = new()
            {
                { "MapActor", "" }, { "MapLease", 0L }, { "MapWriter", 0L }, { "MapMembership", 0L },
                { "EntryEpoch", 0L }, { "LastLogoutWriter", request.Writer }, { "LastLogoutActor", actor }
            };
            var update = new BsonDocument("$set", fields).Add("$unset", new BsonDocument("PendingAdmission", 1));
            location = locationRef;
            await location.CommitRoute(LocationType.Unit, request.RoleId, request.UnitActor, default, async (tx, token) =>
            {
                if (lease != 0 && !await MapInstanceLeaseHelper.TouchForAdmission(rows.Database, tx, lease))
                    throw new RpcException(ErrorCode.ERR_Cancel, "Expired map cannot close a role");
                var changed = await rows.UpdateOneAsync(tx, owner, update, cancellationToken: token);
                if (changed.MatchedCount != 1)
                    throw new RpcException(ErrorCode.ERR_Cancel, "Logout lost its map or Gate authority");
            });
        }
    }
}
