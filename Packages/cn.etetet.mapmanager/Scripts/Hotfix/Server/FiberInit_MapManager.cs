using System.Collections.Generic;

namespace ET.Server
{
    [Invoke(SceneType.MapManager)]
    public class FiberInit_MapManager: AInvokeHandler<FiberInit, ETTask>
    {
        public override async ETTask Handle(FiberInit fiberInit)
        {
            Scene root = fiberInit.Fiber.Root;
            string role = System.Environment.GetEnvironmentVariable("ET_MAP_ROLE");
            if (role == "host")
            {
                await fiberInit.Fiber.CreateFiber(SchedulerType.ThreadPool, IdGenerater.Instance.GenerateId(), SceneType.MapHost, $"MapHost@{root.Name}");
                return;
            }
            if (!string.IsNullOrEmpty(role) && role != "local" && role != "allocator")
                throw new System.ArgumentException("ET_MAP_ROLE must be local, allocator or host.");
            root.AddComponent<MailBoxComponent, int>(MailBoxType.UnOrderedMessage);
            root.AddComponent<TimerComponent>();
            root.AddComponent<CoroutineLockComponent>();
            root.AddComponent<ProcessInnerSender>();
            root.AddComponent<MessageSender>();
            root.AddComponent<LocationProxyComponent>();
            root.AddComponent<MessageLocationSenderComponent>();
            
            MapManagerComponent manager = root.AddComponent<MapManagerComponent>();
            manager.RemoteAllocation = role == "allocator";
            EntityRef<Scene> rootRef = root;
            
            // 注册服务发现
            ServiceDiscoveryProxy serviceDiscoveryProxy = root.AddComponent<ServiceDiscoveryProxy>();
            EntityRef<ServiceDiscoveryProxy> serviceDiscoveryProxyComponentRef = serviceDiscoveryProxy;
            if (manager.RemoteAllocation || fiberInit.Fiber.GetSingleton<ServiceDiscoveryBootstrapSingleton>() == null)
                root.AddComponent<DBManagerComponent>();
            if (manager.RemoteAllocation)
            {
                manager.Boot = System.Guid.NewGuid().ToString("N");
                manager.DrainFile = NodeMaintenance.Marker("ET_MAP_ALLOCATOR_DRAIN_FILE");
                root = rootRef;
                serviceDiscoveryProxy = serviceDiscoveryProxyComponentRef;
                await serviceDiscoveryProxy.SubscribeServiceChange("MapHost", new StringKV
                {
                    { ServiceMetaKey.SceneType, SceneTypeSingleton.Instance.GetSceneName(SceneType.MapHost) },
                    { ServiceMetaKey.Zone, root.Zone().ToString() }
                });
                serviceDiscoveryProxy = serviceDiscoveryProxyComponentRef;
                root = rootRef;
                await serviceDiscoveryProxy.SubscribeServiceChange("MapAllocatorPeers", new StringKV
                {
                    { ServiceMetaKey.SceneType, SceneTypeSingleton.Instance.GetSceneName(SceneType.MapManager) },
                    { ServiceMetaKey.Zone, root.Zone().ToString() }
                });
                serviceDiscoveryProxy = serviceDiscoveryProxyComponentRef;
            }
            await serviceDiscoveryProxy.RegisterToServiceDiscovery(MapAllocatorLeadership.Metadata(role == "allocator" ? 0 : 1));
            
            serviceDiscoveryProxy = serviceDiscoveryProxyComponentRef;
            // 订阅location
            await serviceDiscoveryProxy.SubscribeServiceChange("Location", 
                new StringKV()
                {
                    {ServiceMetaKey.SceneType, SceneTypeSingleton.Instance.GetSceneName(SceneType.Location)},
                });
            root = rootRef;
            if (role == "allocator") root.GetComponent<MapManagerComponent>().RunElection().Coroutine();
            if (root.GetComponent<DBManagerComponent>() != null) MapPlacementRetirement.Monitor(root.GetComponent<MapManagerComponent>()).Coroutine();
        }
    }
}