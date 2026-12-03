namespace ET.Server
{
    public static class TransferArrival
    {
        public static void Publish(Unit unit, bool changeScene)
        {
            Scene scene = unit.Root();
            MapWriterComponent writer = unit.GetComponent<MapWriterComponent>();
            if (writer != null)
            {
                writer.Incoming = false;
                writer.PendingMove = 0;
            }
            unit.AddComponent<TurnComponent>();
            unit.AddComponent<MoveComponent>();
            unit.AddComponent<PathfindingComponent, string>(scene.Name.GetSceneConfigName());
            unit.AddComponent<TargetComponent>();
            UnitGateInfoComponent gate = unit.GetComponent<UnitGateInfoComponent>();
            bool restore = gate != null && gate.RestoreSnapshotOnEntry;
            if (restore) gate.RestoreSnapshotOnEntry = false;
            M2C_StartSceneChange start = M2C_StartSceneChange.Create();
            start.SceneId = scene.Id;
            start.SceneName = scene.Name;
            start.RestoreSnapshot = restore;
            MapMessageHelper.NoticeClient(unit, start, NoticeType.Self);
            if (changeScene || restore)
            {
                M2C_CreateMyUnit me = PlayerRecoveryHelper.CreateSnapshot(unit);
                MapMessageHelper.NoticeClient(unit, me, NoticeType.Self);
            }
            if (unit.GetComponent<AOIEntity>() == null) unit.AddComponent<AOIEntity>();
        }
    }
}
