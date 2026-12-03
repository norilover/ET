using System;
using System.Collections.Generic;
using System.Net;

namespace ET.Server
{
    [Invoke(SceneType.Gate)]
    public class FiberInit_Gate: AInvokeHandler<FiberInit, ETTask>
    {
        public override async ETTask Handle(FiberInit fiberInit)
        {
            Scene root = fiberInit.Fiber.Root;
            root.AddComponent<MailBoxComponent, int>(MailBoxType.UnOrderedMessage);
            root.AddComponent<TimerComponent>();
            root.AddComponent<CoroutineLockComponent>();
            root.AddComponent<ProcessInnerSender>();
            root.AddComponent<MessageSender>();
            if (fiberInit.Fiber.GetSingleton<ServiceDiscoveryBootstrapSingleton>() == null)
            {
                root.AddComponent<DBManagerComponent>();
                EntityRef<Scene> rootRef = root;
                await GateSessionOwnership.EnsureRoleIndex(root);
                root = rootRef;
            }
            root.AddComponent<PlayerComponent>();
            root.AddComponent<GateSessionKeyComponent>().BootId = Guid.NewGuid().ToString("N");
            root.AddComponent<LocationProxyComponent>();
            root.AddComponent<MessageLocationSenderComponent>();

            AddressSingleton addressSingleton = root.GetSingleton<AddressSingleton>();
            int outerPort = AddressHelper.GetSceneOuterPort(root.Fiber(), root.Name.GetSceneConfigName());

            IPEndPoint innerIPOuterPort = new Address(addressSingleton.InnerIP, outerPort);
            
            NetComponent netComponent = root.AddComponent<NetComponent, IKcpTransport>(new UdpTransport(innerIPOuterPort));
            
            // 注册服务发现
            ServiceDiscoveryProxy serviceDiscoveryProxy = root.AddComponent<ServiceDiscoveryProxy>();
            EntityRef<ServiceDiscoveryProxy> serviceDiscoveryProxyComponentRef = serviceDiscoveryProxy;
            
            EntityRef<Scene> gateRef = root;
            string endpoint = netComponent.GetBindPoint().ToString();
            GateAdmission.Configure(root.GetComponent<GateSessionKeyComponent>());
            await serviceDiscoveryProxy.RegisterToServiceDiscovery(GateAdmission.Metadata(root, endpoint));
            
            // 订阅location
            serviceDiscoveryProxy = serviceDiscoveryProxyComponentRef;
            await serviceDiscoveryProxy.SubscribeServiceChange("Location", 
                new StringKV { { ServiceMetaKey.SceneType, SceneTypeSingleton.Instance.GetSceneName(SceneType.Location) },
                    { ServiceMetaKey.Zone, serviceDiscoveryProxy.Zone().ToString() } });
            root = gateRef;
            if (root == null) return;
            GateAdmission.WatchLocation(root).Coroutine();
            GateAdmission.Monitor(root, endpoint).Coroutine();
        }
    }
}
