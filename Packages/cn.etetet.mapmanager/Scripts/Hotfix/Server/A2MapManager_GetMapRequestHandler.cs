namespace ET.Server
{
    [MessageHandler(SceneType.MapManager)]
    public class A2MapManager_GetMapRequestHandler : MessageHandler<Scene, A2MapManager_GetMapRequest, A2MapManager_GetMapResponse>
    {
        protected override async ETTask Run(Scene root, A2MapManager_GetMapRequest request, A2MapManager_GetMapResponse response)
        {
            MapManagerComponent manager = root.GetComponent<MapManagerComponent>();
            using var work = new MapAllocatorRequest(manager);
            if (!work.Accepted)
            {
                response.Error = ErrorCode.ERR_Cancel;
                return;
            }
            if (manager.RemoteAllocation && request.AllocationId == 0)
            {
                response.Error = ErrorCode.ERR_RpcFail;
                response.Message = "Remote map allocation requires an allocation id.";
                return;
            }
            try
            {
                string mapName = request.MapName;
                MapCopy copy = await manager.GetMapAsync(mapName, request.MapId, request.UnitId, request.AllocationId);
                if (copy == null)
                {
                    response.Error = ErrorCode.ERR_NotFoundActor;
                    return;
                }
                response.MapName = mapName;
                response.MapId = copy.Id;
                response.MapActorId = copy.MapActor;
            }
            catch (RpcException e) when (e.Error == ErrorCode.ERR_Cancel)
            {
                response.Error = e.Error;
            }
        }
    }
}