namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class A2Map_GrantItemRewardHandler : MessageLocationHandler<Unit, A2Map_GrantItemReward, Map2A_GrantItemReward>
    {
        protected override async ETTask Run(Unit unit, A2Map_GrantItemReward request, Map2A_GrantItemReward response)
        {
            response.Error = await InventorySettlement.Grant(unit, request.OperationId, request.ItemConfigId, request.Count);
        }
    }
}