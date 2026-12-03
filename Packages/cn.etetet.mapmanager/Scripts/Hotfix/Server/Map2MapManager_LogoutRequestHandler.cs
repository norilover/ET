namespace ET.Server
{
    [MessageHandler(SceneType.MapManager)]
    public class Map2MapManager_LogoutRequestHandler : MessageHandler<Scene, Map2MapManager_LogoutRequest, Map2MapManager_LogoutResponse>
    {
        protected override async ETTask Run(Scene root, Map2MapManager_LogoutRequest request, Map2MapManager_LogoutResponse response)
        {
            using var work = new MapAllocatorRequest(root.GetComponent<MapManagerComponent>());
            if (!work.Accepted) { response.Error = ErrorCode.ERR_Cancel; return; }
            string name = request.MapName;
            long id = request.MapId, player = request.UnitId;
            EntityRef<Scene> rootRef = root;
            using var guard = await root.CoroutineLockComponent.Wait(CoroutineLockType.MapPlacement, name.GetLongHashCode());
            root = rootRef;
            MapManagerComponent manager = root.GetComponent<MapManagerComponent>();
            if (!manager.AcceptsWork()) { response.Error = ErrorCode.ERR_Cancel; return; }
            MapCopy copy = manager.GetMap(name, id);
            if (copy == null) return;
            if (copy.Status == MapCopyStatus.WaitFinish) return;
            try
            {
                await MapRosterRecovery.Notify(copy, player, false);
            }
            catch (RpcException e) when (e.Error == ErrorCode.ERR_Cancel) { response.Error = e.Error; }
        }
    }
}