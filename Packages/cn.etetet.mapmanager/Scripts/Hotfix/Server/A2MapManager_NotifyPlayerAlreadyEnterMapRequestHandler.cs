namespace ET.Server
{
    [MessageHandler(SceneType.MapManager)]
    public class A2MapManager_NotifyPlayerAlreadyEnterMapRequestHandler : MessageHandler<Scene, A2MapManager_NotifyPlayerAlreadyEnterMapRequest, A2MapManager_NotifyPlayerAlreadyEnterMapResponse>
    {
        protected override async ETTask Run(Scene root, A2MapManager_NotifyPlayerAlreadyEnterMapRequest request, A2MapManager_NotifyPlayerAlreadyEnterMapResponse response)
        {
            using var work = new MapAllocatorRequest(root.GetComponent<MapManagerComponent>());
            if (!work.Accepted) { response.Error = ErrorCode.ERR_Cancel; return; }
            string map = request.MapName;
            long id = request.MapId, previous = request.PreMapCopyId, player = request.UnitId;
            EntityRef<Scene> rootRef = root;
            using var guard = await root.CoroutineLockComponent.Wait(CoroutineLockType.MapPlacement, map.GetLongHashCode());
            root = rootRef;
            MapManagerComponent manager = root.GetComponent<MapManagerComponent>();
            if (!manager.AcceptsWork()) { response.Error = ErrorCode.ERR_Cancel; return; }
            MapCopy copy = manager.GetMap(map, id);
            if (copy == null || copy.Status == MapCopyStatus.WaitFinish) { response.Error = ErrorCode.ERR_NotFoundActor; return; }
            try
            {
                await MapRosterRecovery.Notify(copy, player, true);
                root = rootRef;
                MapCopy from = root.GetComponent<MapManagerComponent>().GetMap(map, previous);
                if (from != null && from.Id != id)
                {
                    await MapRosterRecovery.Notify(from, player, false);
                }
            }
            catch (RpcException e) when (e.Error == ErrorCode.ERR_Cancel) { response.Error = e.Error; }
        }
    }
}