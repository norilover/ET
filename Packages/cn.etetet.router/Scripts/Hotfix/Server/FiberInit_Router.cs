using System;
using System.Collections.Generic;
using System.Net;

namespace ET.Server
{
    [Invoke(SceneType.Router)]
    public class FiberInit_Router: AInvokeHandler<FiberInit, ETTask>
    {
        public override async ETTask Handle(FiberInit fiberInit)
        {
            Scene root = fiberInit.Fiber.Root;
            root.AddComponent<MailBoxComponent, int>(MailBoxType.UnOrderedMessage);
            root.AddComponent<TimerComponent>();
            root.AddComponent<CoroutineLockComponent>();
            root.AddComponent<ProcessInnerSender>();
            root.AddComponent<MessageSender>();

            AddressSingleton addressSingleton = root.GetSingleton<AddressSingleton>();
            int outerPort = AddressHelper.GetSceneOuterPort(root.Fiber(), root.Name.GetSceneConfigName());
            string innerIP = addressSingleton.InnerIP;
            string bindIp = Environment.GetEnvironmentVariable("ET_ROUTER_BIND_IP") ?? addressSingleton.OuterIP;
            var listen = new IPEndPoint(IPAddress.Parse(bindIp), outerPort);
            RouterComponent routerComponent = root.AddComponent<RouterComponent, IPEndPoint, string>(listen, innerIP);
            routerComponent.DrainFile = NodeMaintenance.Marker("ET_ROUTER_DRAIN_FILE");
            routerComponent.Boot = Guid.NewGuid().ToString("N");
            IPEndPoint local = routerComponent.GetBindPoint();
            string publicIp = Environment.GetEnvironmentVariable("ET_ROUTER_PUBLIC_IP");
            IPAddress advertisedIp = publicIp == null ? local.Address : IPAddress.Parse(publicIp);
            if (advertisedIp.Equals(IPAddress.Any) || advertisedIp.Equals(IPAddress.IPv6Any))
            {
                throw new InvalidOperationException("ET_ROUTER_PUBLIC_IP is required for a wildcard bind");
            }
            string publicPort = Environment.GetEnvironmentVariable("ET_ROUTER_PUBLIC_PORT");
            int port = local.Port;
            if (publicPort != null && (!int.TryParse(publicPort, out port) || port < 1 || port > IPEndPoint.MaxPort))
            {
                throw new ArgumentException("invalid ET_ROUTER_PUBLIC_PORT");
            }
            var advertised = new IPEndPoint(advertisedIp, port);
            
            // 注册服务发现
            ServiceDiscoveryProxy serviceDiscoveryProxy = root.AddComponent<ServiceDiscoveryProxy>();
            await RouterAdmission.Register(routerComponent, serviceDiscoveryProxy, advertised.ToString());
        }
    }
}
