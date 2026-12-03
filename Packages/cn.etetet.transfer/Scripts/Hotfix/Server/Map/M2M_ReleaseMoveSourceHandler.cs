namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class M2M_ReleaseMoveSourceHandler : MessageHandler<Unit, M2M_ReleaseMoveSource>
    {
        protected override async ETTask Run(Unit unit, M2M_ReleaseMoveSource message)
        {
            MapWriterComponent writer = unit.GetComponent<MapWriterComponent>();
            if (writer != null && !writer.Incoming && message.MoveId != 0 && writer.PendingMove == message.MoveId)
            {
                unit.GetParent<UnitComponent>().Remove(unit.Id);
            }
            await ETTask.CompletedTask;
        }
    }
}
