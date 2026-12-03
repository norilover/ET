using System;

namespace ET.Server
{
    [MessageHandler(SceneType.MapHost)]
    public class MapHost_CreateRequestHandler : MessageHandler<Scene, MapHost_CreateRequest, MapHost_CreateResponse>
    {
        protected override async ETTask Run(Scene root, MapHost_CreateRequest request, MapHost_CreateResponse response)
        {
            MapHostComponent host = root.GetComponent<MapHostComponent>();
            EntityRef<MapHostComponent> hostRef = host;
            ++host.Creating;
            try
            {
                await CreateMap(root, request, response);
            }
            finally
            {
                host = hostRef;
                if (host != null) --host.Creating;
            }
        }

        private static async ETTask CreateMap(Scene root, MapHost_CreateRequest request, MapHost_CreateResponse response)
        {
            long token = request.CreationId;
            string mapName = request.MapName;
            long mapId = request.MapId;
            string boot = request.HostBoot;
            EntityRef<Scene> rootRef = root;
            using var guard = await root.CoroutineLockComponent.Wait(CoroutineLockType.MapHostCreation, token);
            root = rootRef;
            MapHostComponent host = root.GetComponent<MapHostComponent>();
            if (token == 0 || mapId == 0 || host.Boot != boot ||
                !await MapPlacementStore.Owns(root, mapName, mapId, token, boot))
            {
                response.Error = ErrorCode.ERR_Cancel;
                return;
            }

            root = rootRef;
            host = root.GetComponent<MapHostComponent>();
            if (!host.Fibers.TryGetValue(token, out long fiberId))
            {
                var config = root.Fiber().GetSingleton<MapConfigCategory>().GetByName(mapName);
                if (!MapHostAdmission.Supports(host.Types, config.CopyType) || host.Fibers.Count >= MapHostAdmission.CurrentLimit(host))
                {
                    response.Error = ErrorCode.ERR_MapHostRefusedCreation;
                    return;
                }
                host.Fibers.Add(token, 0); // reserve one slot before yielding
                try
                {
                    fiberId = await root.Fiber().CreateFiber(SchedulerType.ThreadPool, mapId, SceneType.Map, $"{mapName}@{mapId}");
                }
                catch
                {
                    root = rootRef;
                    root?.GetComponent<MapHostComponent>().Fibers.Remove(token);
                    throw;
                }
                root = rootRef;
                if (root == null) throw new InvalidOperationException("Map host stopped during creation.");
                root.GetComponent<MapHostComponent>().Fibers[token] = fiberId;
            }
            ActorId actor = new ActorId(root.GetSingleton<AddressSingleton>().InnerAddress, new FiberInstanceId(fiberId));
            var probe = (Map_QueryAdmissionResponse)await root.GetComponent<MessageSender>().Call(actor, Map_QueryAdmission.Create());
            response.MapActorId = actor;
            response.LeaseId = probe.LeaseId;
            response.Accepting = probe.Accepting && !probe.HostDraining;
            response.Retired = probe.Retired;
        }
    }
}