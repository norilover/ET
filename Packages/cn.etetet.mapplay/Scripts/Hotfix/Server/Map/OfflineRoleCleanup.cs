using System;
using System.Collections.Generic;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Server
{
    public static class OfflineRoleCleanup
    {
        public static BsonDocument ExpiredFilter(long lease)
        {
            var expires = new BsonDocument("$add", new BsonArray { "$Until", GateSessionKeyComponent.OfflineGraceMilliseconds });
            return new BsonDocument("MapMembership", lease).Add("MapLease", lease).Add("Until", new BsonDocument("$type", "date"))
                    .Add("$expr", new BsonDocument("$lte", new BsonArray { expires, "$$NOW" }));
        }

        public static async ETTask Monitor(Scene map)
        {
            EntityRef<Scene> mapRef = map;
            long lease = map.GetComponent<MapInstanceLeaseComponent>().LeaseId;
            // A lost commit reply must still dispose the original local Unit after a replay.
            var pending = new Dictionary<long, (long Epoch, long Writer, ActorId Actor)>();
            while (true)
            {
                await map.TimerComponent.WaitAsync(GateSessionKeyComponent.OfflineGraceMilliseconds / 4);
                map = mapRef;
                if (map == null || !MapInstanceLeaseHelper.CanServe(map)) return;
                try
                {
                    var rows = GateSessionOwnership.Collection(map);
                    var candidates = await rows.Find(ExpiredFilter(lease).Add("Move", new BsonDocument("$exists", false)))
                            .Project(Builders<BsonDocument>.Projection.Include("RoleId").Include("Epoch").Include("MapWriter").Include("MapActor"))
                            .ToListAsync();
                    map = mapRef;
                    if (map == null) return;
                    foreach (var role in candidates)
                    {
                        long id = role["RoleId"].ToInt64();
                        var unit = map.GetComponent<UnitComponent>().Get(id);
                        long token = role["MapWriter"].ToInt64();
                        if (token == 0) continue;
                        ActorId actor;
                        if (unit != null)
                        {
                            if (unit.GetComponent<MapWriterComponent>()?.Token != token) continue;
                            actor = unit.GetActorId();
                        }
                        else
                        {
                            actor = await map.GetComponent<LocationProxyComponent>().Get(LocationType.Unit, id);
                            map = mapRef;
                            if (map == null) return;
                        }
                        if (actor != default && actor.ToString() == role["MapActor"].AsString)
                            pending[id] = (role["Epoch"].ToInt64(), token, actor);
                    }
                    foreach (long id in new List<long>(pending.Keys))
                    {
                        map = mapRef;
                        if (map == null) return;
                        try
                        {
                            var intent = pending[id];
                            var close = Map2Location_CloseRole.Create();
                            close.RoleId = id;
                            close.SessionEpoch = intent.Epoch;
                            close.Writer = intent.Writer;
                            close.UnitActor = intent.Actor;
                            close.ExpiredSessionMapLease = lease;
                            var result = await map.GetComponent<LocationProxyComponent>().CallPrimaryWithRetry(id, close);
                            if (result.Error == ErrorCode.ERR_Success)
                            {
                                map = mapRef;
                                if (map == null) return;
                                var units = map.GetComponent<UnitComponent>();
                                var unit = units.Get(id);
                                if (unit != null && unit.GetActorId() == intent.Actor && unit.GetComponent<MapWriterComponent>()?.Token == intent.Writer)
                                    units.Remove(id);
                                pending.Remove(id);
                            }
                            else if (result.Error == ErrorCode.ERR_Cancel)
                            {
                                pending.Remove(id); // Renewed, transferred or another writer won.
                            }
                        }
                        catch (RpcException ex) when (ex.Error == ErrorCode.ERR_Cancel)
                        {
                            pending.Remove(id);
                        }
                        catch (Exception ex)
                        {
                            Log.Warning($"Offline role cleanup pending for {id}: {ex.Message}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Warning($"Offline role cleanup will retry on map lease {lease}: {ex.Message}");
                }
                map = mapRef;
                if (map == null) return;
            }
        }
    }
}
