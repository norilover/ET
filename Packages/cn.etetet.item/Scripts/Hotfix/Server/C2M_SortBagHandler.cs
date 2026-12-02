namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class C2M_SortBagHandler : MessageLocationHandler<Unit, C2M_SortBag, M2C_SortBag>
    {
        protected override async ETTask Run(Unit unit, C2M_SortBag request, M2C_SortBag response)
        {
            (response.Error, response.Version) = await ItemJournalExecutor.Execute(unit, request.ExpectedVersion,
                request.OperationId, "sort", ItemHelper.SortBag);
        }
    }
}
