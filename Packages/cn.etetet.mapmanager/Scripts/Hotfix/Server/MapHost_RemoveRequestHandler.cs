namespace ET.Server
{
    [MessageHandler(SceneType.MapHost)]
    public class MapHost_RemoveRequestHandler : MessageHandler<Scene, MapHost_RemoveRequest, MapHost_RemoveResponse>
    {
        protected override async ETTask Run(Scene root, MapHost_RemoveRequest request, MapHost_RemoveResponse response)
        {
            long token = request.CreationId;
            string boot = request.HostBoot;
            EntityRef<Scene> rootRef = root;
            using var guard = await root.CoroutineLockComponent.Wait(CoroutineLockType.MapHostCreation, token);
            root = rootRef;
            MapHostComponent host = root.GetComponent<MapHostComponent>();
            // A replacement process cannot contain a Fiber created by the previous boot.
            if (host.Boot != boot || !host.Fibers.TryGetValue(token, out long fiberId)) return;
            if (!await MapPlacementStore.CanRemove(root, token, boot))
            {
                response.Error = ErrorCode.ERR_Cancel;
                return;
            }
            root = rootRef;
            await root.Fiber().RemoveFiber(fiberId);
            root = rootRef;
            root?.GetComponent<MapHostComponent>().Fibers.Remove(token);
        }
    }
}