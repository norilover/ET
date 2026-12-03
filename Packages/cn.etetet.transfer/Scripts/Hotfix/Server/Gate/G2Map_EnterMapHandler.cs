namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class G2Map_EnterMapHandler : MessageHandler<Scene, G2Map_EnterMap, Map2G_EnterMap>
    {
        protected override async ETTask Run(Scene scene, G2Map_EnterMap request, Map2G_EnterMap response)
        {
            EntityRef<Scene> sceneRef = scene;
            if (request.FailedActor != default)
            {
                if (request.SessionEpoch <= 0 || !await PlayerRecoveryHelper.TryRetireExpiredMap(scene, request.PlayerId,
                            request.SessionEpoch, request.FailedActor))
                {
                    response.Error = ErrorCode.ERR_Timeout;
                    response.Message = "Previous map ownership is still active or could not be confirmed";
                    return;
                }
            }
            scene = sceneRef;
            Unit unit = UnitFactory.Create(scene, request.PlayerId, request.UnitConfigId);
            UnitGateInfoComponent binding = unit.AddComponent<UnitGateInfoComponent>();
            binding.ActorId = request.GateActorId;
            binding.SessionEpoch = request.SessionEpoch;
            binding.RestoreSnapshotOnEntry = request.SessionEpoch > 0;
            string mapName = request.MapName;
            long mapId = request.MapId;
            EntityRef<Unit> unitRef = unit;
            if (request.SessionEpoch > 0)
            {
                mapName = await PlayerRecoveryHelper.LoadForEntry(unit, request.MapName, request.SessionEpoch);
                if (mapName != request.MapName)
                {
                    mapId = 0;
                }
            }
            unit = unitRef;
            await unit.Fiber().WaitFrameFinish();
            unit = unitRef;
            await TransferHelper.TransferLock(unit, mapName, mapId, true);
        }
    }
}
