using System;

namespace ET.Server
{
    [Invoke(SceneType.MapHost)]
    public class FiberInit_MapHost : AInvokeHandler<FiberInit, ETTask>
    {
        public override async ETTask Handle(FiberInit fiberInit)
        {
            Scene root = fiberInit.Fiber.Root;
            root.AddComponent<MailBoxComponent, int>(MailBoxType.UnOrderedMessage);
            root.AddComponent<TimerComponent>();
            root.AddComponent<CoroutineLockComponent>();
            root.AddComponent<ProcessInnerSender>();
            root.AddComponent<MessageSender>();
            root.AddComponent<DBManagerComponent>();
            MapHostComponent host = root.AddComponent<MapHostComponent>();
            host.Boot = Guid.NewGuid().ToString("N");
            if (!int.TryParse(Environment.GetEnvironmentVariable("ET_MAP_HOST_SLOTS"), out host.Slots) || host.Slots <= 0)
            {
                throw new InvalidOperationException("ET_MAP_HOST_SLOTS must be a positive integer on a map host.");
            }
            host.DrainFile = NodeMaintenance.Marker("ET_MAP_HOST_DRAIN_FILE");
            host.Types = MapHostAdmission.ParseTypes(Environment.GetEnvironmentVariable("ET_MAP_HOST_TYPES"));
            host.CapacityFile = Environment.GetEnvironmentVariable("ET_MAP_HOST_SLOTS_FILE");
            EntityRef<MapHostComponent> hostRef = host;
            EntityRef<Scene> rootRef = root;
            long deadline = MapHostAdmission.LeaseDeadline();
            long until = await MapPlacementStore.StartHost(root, host.Boot);
            root = rootRef;
            host = hostRef;
            if (host == null || root == null) return;
            host.LeaseDeadline = deadline;
            var clock = new MapHostLeaseClock();
            clock.Publish(until, deadline);
            root.Fiber().AddSingleton(clock);
            MapHostAdmission.RenewLease(host).Coroutine();
            int limit = MapHostAdmission.CurrentLimit(host);
            await root.AddComponent<ServiceDiscoveryProxy>().RegisterToServiceDiscovery(MapHostAdmission.Metadata(host, limit, 0));
            host = hostRef;
            MapHostAdmission.Watch(host, limit, 0).Coroutine();
        }
    }
}