namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class G2Map_RebindSessionHandler : MessageLocationHandler<Unit, G2Map_RebindSession, Map2G_RebindSession>
    {
        protected override async ETTask Run(Unit unit, G2Map_RebindSession request, Map2G_RebindSession response)
        {
            if (!MapInstanceLeaseHelper.CanServe(unit.Root()))
            {
                response.Error = ErrorCode.ERR_Timeout;
                return;
            }
            EntityRef<Unit> unitRef = unit;
            if (!await PlayerRecoveryHelper.RefreshBinding(unit, request.SessionEpoch))
            {
                response.Error = ErrorCode.ERR_Cancel;
                response.Message = "Gate session no longer owns this map writer";
                return;
            }
            unit = unitRef;
            if (unit == null || !MapInstanceLeaseHelper.CanServe(unit.Root()))
            {
                response.Error = ErrorCode.ERR_Timeout;
                return;
            }
            UnitGateInfoComponent binding = unit.GetComponent<UnitGateInfoComponent>();
            if (binding == null || !UnitGateBinding.CanBind(binding.ActorId, binding.SessionEpoch, request.GateActorId, request.SessionEpoch))
            {
                response.Error = ErrorCode.ERR_Cancel;
                response.Message = "Map session binding has changed";
                return;
            }

            // 由 Unit 的有序邮箱串行处理，后续输入必须匹配同一个地址和代次。
            binding.ActorId = request.GateActorId;
            binding.SessionEpoch = request.SessionEpoch;
            MapWriterComponent writer = unit.GetComponent<MapWriterComponent>();
            if (writer.Incoming)
            {
                writer.Token = writer.PendingMove;
                binding.RestoreSnapshotOnEntry = true;
                TransferArrival.Publish(unit, true);
                return;
            }
            writer.PendingMove = 0;
            if (unit.GetComponent<AOIEntity>() == null) unit.AddComponent<AOIEntity>();
            M2C_StartSceneChange scene = M2C_StartSceneChange.Create();
            scene.RestoreSnapshot = true;
            scene.SceneId = unit.Scene().Id;
            scene.SceneName = unit.Scene().Name;
            MapMessageHelper.NoticeClient(unit, scene, NoticeType.Self);
            M2C_CreateMyUnit me = PlayerRecoveryHelper.CreateSnapshot(unit);
            MapMessageHelper.NoticeClient(unit, me, NoticeType.Self);
            M2C_CreateUnits nearby = M2C_CreateUnits.Create();
            foreach (EntityRef<AOIEntity> visibleRef in unit.GetComponent<AOIEntity>().GetSeeUnits().Values)
            {
                AOIEntity visible = visibleRef;
                if (visible != null && visible.Unit.Id != unit.Id)
                {
                    nearby.Units.Add(UnitHelper.CreateUnitInfo(visible.Unit));
                }
            }
            MapMessageHelper.NoticeClient(unit, nearby, NoticeType.Self);
        }
    }
}
