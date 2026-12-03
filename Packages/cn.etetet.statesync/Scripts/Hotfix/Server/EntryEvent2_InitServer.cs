using System.Linq;

using System;
using System.Collections.Generic;
using System.Xml.Linq;

namespace ET.Server
{
    [Event(SceneType.StateSync)]
    public class EntryEvent2_InitServer: AEvent<Scene, EntryEvent2>
    {
        protected override async ETTask Run(Scene root, EntryEvent2 args)
        {
            LoginMessageLogHelper.IgnoreSensitiveMessages(typeof(G2R_GetLoginKey));
            LogMsg.Instance.AddIgnore(typeof(ServiceHeartbeatRequest));
            LogMsg.Instance.AddIgnore(typeof(ServiceHeartbeatResponse));
            
            Fiber fiber = root.Fiber;
            EntityRef<Scene> rootRef = root;
            
            if (NodeMaintenance.Enabled) World.Instance.AddSingleton<NodeMaintenance>();
            var maintenanceScenes = new List<XElement>();
            NodeMaintenance.Inventory(Array.Empty<XElement>(), false);
            int process = Options.Instance.Process;
            StartProcessConfig startProcessConfig = fiber.GetSingleton<StartProcessConfigCategory>().Get(process);
            
            World.Instance.AddSingleton<AddressSingleton>();
            // 先看环境变量是否有地址传过来，如果没有，则使用StartProcessConfig的地址跟端口
            AddressHelper.SetInnerIPInnerPortOuterIP(fiber, startProcessConfig);
            
            // 因为bind的地址有可能是0.0.0.0:0,NetInner创建完成会设置具体的地址到AddressSingleton中
            await fiber.CreateFiber(SchedulerType.ThreadPool, 0, IdGenerater.Instance.GenerateId(), SceneType.NetInner,
                $"NetInner@{process}@{Options.Instance.ReplicaIndex}");

            await fiber.CreateFiber(SchedulerType.ThreadPool, 0, IdGenerater.Instance.GenerateId(), SceneType.ServiceDiscoveryAgent,
                $"ServiceDiscoveryAgent@{process}@{Options.Instance.ReplicaIndex}");

            if (startProcessConfig != null)
            {
                // 根据配置创建纤程
                var scenes = fiber.GetSingleton<StartSceneConfigCategory>().GetByProcess(process);

                foreach (StartSceneConfig startConfig in scenes.OrderBy(entry => IdGenerater.Instance.RegistrationSlot != 0 && entry.SceneType == "ServiceDiscovery" ? 0 : 1))
                {
                    int sceneType = SceneTypeSingleton.Instance.GetSceneType(startConfig.SceneType);
                    if (NodeMaintenance.Enabled)
                    {
                        string name = $"{startConfig.Name}@{process}@{Options.Instance.ReplicaIndex}";
                        string role = startConfig.SceneType.ToLowerInvariant();
                        if (sceneType == SceneType.MapManager)
                        {
                            role = Environment.GetEnvironmentVariable("ET_MAP_ROLE") ?? "local";
                            if (role == "host") name = "MapHost@" + name;
                        }
                        maintenanceScenes.Add(new XElement("scene", new XAttribute("role", role),
                                new XAttribute("name", name), new XAttribute("zone", startConfig.Zone)));
                    }
                    if (sceneType == SceneType.ServiceDiscovery)
                    {
                        await fiber.CreateFiber(SchedulerType.ThreadPool, 0, startConfig.Id, sceneType,
                            $"{startConfig.Name}@{process}@{Options.Instance.ReplicaIndex}");
                    }
                    else
                    {
                        await fiber.CreateFiber(SchedulerType.ThreadPool, startConfig.Zone, startConfig.Id, sceneType,
                            $"{startConfig.Name}@{process}@{Options.Instance.ReplicaIndex}");
                    }
                }
            }

            NodeMaintenance.Inventory(maintenanceScenes.ToArray(), true);
            root = rootRef;
            if (Options.Instance.Console == 1)
            {
                root.AddComponent<ConsoleComponent>();
            }
        }
    }
}
