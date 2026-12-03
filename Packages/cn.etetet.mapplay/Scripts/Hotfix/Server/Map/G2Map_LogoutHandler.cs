namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class G2Map_LogoutHandler : MessageLocationHandler<Unit, G2Map_Logout, Map2G_Logout>
    {
        protected override async ETTask Run(Unit unit, G2Map_Logout request, Map2G_Logout response)
        {
            UnitGateInfoComponent binding = unit.GetComponent<UnitGateInfoComponent>();
            if (binding.SessionEpoch != request.SessionEpoch || binding.SessionEpoch > 0 && binding.ActorId != request.GateActorId)
            {
                response.Error = ErrorCode.ERR_Cancel;
                return;
            }
            EntityRef<Unit> unitRef = unit;
            Scene root = unit.Root();
            EntityRef<ServiceDiscoveryProxy> discovery = root.GetComponent<ServiceDiscoveryProxy>();
            var notice = Map2MapManager_LogoutRequest.Create();
            notice.MapName = unit.Scene().Name.GetSceneConfigName();
            notice.UnitId = unit.Id;
            notice.MapId = unit.Scene().Id;
            if (binding.SessionEpoch > 0)
            {
                var writer = unit.GetComponent<MapWriterComponent>();
                if (writer == null || writer.PendingMove != 0)
                {
                    response.Error = ErrorCode.ERR_Cancel;
                    return;
                }
                var close = Map2Location_CloseRole.Create();
                close.RoleId = unit.Id;
                close.Writer = writer.Token;
                close.UnitActor = unit.GetActorId();
                close.SessionEpoch = binding.SessionEpoch;
                var result = await root.GetComponent<LocationProxyComponent>().CallPrimaryWithRetry(unit.Id, close);
                if (result.Error != ErrorCode.ERR_Success)
                {
                    response.Error = result.Error;
                    response.Message = result.Message;
                    return;
                }
                unit = unitRef;
                unit?.GetParent<UnitComponent>().Remove(notice.UnitId);
                // Durable capacity is already zero; the allocator also repairs a lost notification.
                MapAllocatorRoute.NotifyCommittedMember(discovery, notice).Coroutine();
                return;
            }
            await MapAllocatorRoute.Call(discovery, notice);
            unit = unitRef;
            await unit.RemoveLocation(LocationType.Unit);
            unit = unitRef;
            unit.GetParent<UnitComponent>().Remove(unit.Id);
        }
    }
}
