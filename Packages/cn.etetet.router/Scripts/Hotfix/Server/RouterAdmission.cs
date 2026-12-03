using System;
using System.IO;

namespace ET.Server
{
    public static class RouterAdmission
    {
        private const int PollMilliseconds = 1000;

        public static bool RejectNew(RouterComponent router)
        {
            return !router.Ready || File.Exists(router.DrainFile);
        }

        public static async ETTask Register(RouterComponent router, ServiceDiscoveryProxy proxy, string endpoint)
        {
            bool draining = File.Exists(router.DrainFile);
            EntityRef<RouterComponent> routerRef = router;
            await proxy.RegisterToServiceDiscovery(Metadata(endpoint, draining));
            router = routerRef;
            if (router == null) return;
            router.Ready = true;
            MonitorRouter(router, endpoint, draining).Coroutine();
        }

        private static StringKV Metadata(string endpoint, bool draining)
        {
            return new StringKV
            {
                { ServiceMetaKey.OuterIPOuterPort, endpoint },
                { "RouterDraining", draining ? "1" : "0" }
            };
        }

        private static async ETTask MonitorRouter(RouterComponent router, string endpoint, bool? publishedDraining)
        {
            EntityRef<RouterComponent> routerRef = router;
            while (router != null)
            {
                Scene root = router.Root();
                bool draining = File.Exists(router.DrainFile);
                bool awaitingPublication = publishedDraining != draining;
                int pending = router.ChildrenCount() - router.Connected + (awaitingPublication ? 1 : 0);
                NodeMaintenance.Publish("router", root.Name, router.Boot, router.Ready, draining, draining || awaitingPublication ? 0 : 1,
                        router.Connected, pending, zone: root.Zone());
                if (awaitingPublication)
                {
                    try
                    {
                        await root.GetComponent<ServiceDiscoveryProxy>().RegisterToServiceDiscovery(Metadata(endpoint, draining));
                        publishedDraining = draining;
                    }
                    catch (Exception e)
                    {
                        publishedDraining = null;
                        Log.Warning($"Router admission update failed: {e.Message}");
                    }
                }
                router = routerRef;
                if (router == null) return;
                await router.Root().TimerComponent.WaitAsync(PollMilliseconds);
                router = routerRef;
            }
        }

        private static bool HasLoginRoute(Scene root)
        {
            ServiceDiscoveryProxy discovery = root.GetComponent<ServiceDiscoveryProxy>();
            if (discovery.GetBySceneType(SceneType.Realm).Count == 0) return false;
            foreach (ServiceInfo router in discovery.GetBySceneType(SceneType.Router))
            {
                if (!router.Metadata.TryGetValue("RouterDraining", out string drain) || drain != "1") return true;
            }
            return false;
        }

        public static async ETTask MonitorManager(RouterManagerAddressComponent manager)
        {
            EntityRef<RouterManagerAddressComponent> managerRef = manager;
            while (manager != null)
            {
                Scene root = manager.Root();
                bool draining = File.Exists(manager.DrainFile);
                bool ready = manager.Ready && HasLoginRoute(root);
                NodeMaintenance.Publish("routermanager", root.Name, manager.Boot, ready, draining, ready && !draining ? 1 : 0,
                        0, manager.Pending, zone: root.Zone());
                await root.TimerComponent.WaitAsync(PollMilliseconds);
                manager = managerRef;
            }
        }
    }
}
