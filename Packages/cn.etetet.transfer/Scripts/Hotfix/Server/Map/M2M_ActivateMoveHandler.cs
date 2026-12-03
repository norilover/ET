namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class M2M_ActivateMoveHandler : MessageLocationHandler<Unit, M2M_ActivateMove, Map2Map_ActivateMove>
    {
        protected override async ETTask Run(Unit unit, M2M_ActivateMove request, Map2Map_ActivateMove response)
        {
            MapWriterComponent writer = unit.GetComponent<MapWriterComponent>();
            if (writer == null || writer.Token != request.MoveId || !MapInstanceLeaseHelper.CanServe(unit.Root()))
            {
                response.Error = ErrorCode.ERR_Cancel;
                return;
            }
            if (writer.PendingMove == 0) return;
            EntityRef<Unit> unitRef = unit;
            if (!await MapRoleProgressStore.IsActiveBinding(unit, unit.GetComponent<UnitGateInfoComponent>().SessionEpoch))
            {
                response.Error = ErrorCode.ERR_Cancel;
                return;
            }
            unit = unitRef;
            if (unit == null || !MapInstanceLeaseHelper.CanServe(unit.Root()))
            {
                response.Error = ErrorCode.ERR_Timeout;
                return;
            }
            writer = unit.GetComponent<MapWriterComponent>();
            if (writer.PendingMove == 0) return;
            if (!writer.Incoming || writer.PendingMove != request.MoveId)
            {
                response.Error = ErrorCode.ERR_Cancel;
                return;
            }
            TransferArrival.Publish(unit, writer.ChangeScene);
        }
    }
}
