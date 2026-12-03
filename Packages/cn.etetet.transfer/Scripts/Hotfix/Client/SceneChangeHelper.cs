namespace ET.Client
{
    public static partial class SceneChangeHelper
    {
        public static async ETTask SceneChangeTo(Scene root, long sceneId, string sceneName, bool restoreSnapshot = false)
        {
            EntityRef<Scene> rootRef = root;
            CurrentScenesComponent scenes = root.GetComponent<CurrentScenesComponent>();
            long connection = root.GetComponent<ClientSenderComponent>()?.fiberId ?? 0;
            bool changeScene = restoreSnapshot || TransferSceneHelper.IsChangeScene(root.Fiber(), scenes.Scene?.Name, sceneName);
            if (changeScene)
            {
                scenes.Scene?.Dispose();
                Scene next = CurrentSceneFactory.Create(sceneId, sceneName, scenes);
                next.AddComponent<UnitComponent>();
            }

            EntityRef<Scene> sceneRef = scenes.Scene;
            if (changeScene && !await WaitUnitCreateFinish(scenes.Scene)) return;
            root = rootRef;
            if (!IsCurrent(root, sceneRef, connection)) return;
            EventSystem.Instance.Publish(root, new SceneChangeStart { ChangeScene = changeScene });
            if (changeScene)
            {
                await NavmeshComponent.Instance.Load(sceneName.GetSceneConfigName());
            }
            root = rootRef;
            if (!IsCurrent(root, sceneRef, connection)) return;
            EventSystem.Instance.Publish(root, new SceneChangeFinish());
            using var guard = await root.CoroutineLockComponent.Wait(CoroutineLockType.SceneChange, 0);
            root = rootRef;
            if (!IsCurrent(root, sceneRef, connection)) return;

            ClientSenderComponent sender = root.GetComponent<ClientSenderComponent>();
            if (sender != null) sender.MapSnapshotApplied = true;
            root.GetComponent<CurrentScenesComponent>().Progress = 100;
            root.GetComponent<ObjectWait>().Notify(new Wait_SceneChangeFinish());
        }

        private static bool IsCurrent(Scene root, Scene scene, long connection)
        {
            if (root == null || scene == null || root.GetComponent<CurrentScenesComponent>()?.Scene != scene) return false;
            ClientSenderComponent sender = root.GetComponent<ClientSenderComponent>();
            return (sender?.fiberId ?? 0) == connection && sender?.ConnectionLost != true;
        }

        private static async ETTask<bool> WaitUnitCreateFinish(Scene scene)
        {
            EntityRef<Scene> sceneRef = scene;
            Wait_CreateMyUnit snapshot = await scene.GetComponent<ObjectWait>().Wait<Wait_CreateMyUnit>()
                    .TimeoutAsync(ClientSenderComponent.SnapshotTimeoutMs);
            scene = sceneRef;
            if (scene == null || snapshot.Error != WaitTypeError.Success || snapshot.Message == null) return false;

            Unit unit = UnitFactory.Create(scene, snapshot.Message.Unit);
            unit.AddComponent<TargetComponent>();
            unit.AddComponent<SpellComponent>();
            scene.GetComponent<UnitComponent>().Add(unit);
            EventSystem.Instance.Publish(scene, new AfterMyUnitCreate { Unit = unit });
            return true;
        }
    }
}
