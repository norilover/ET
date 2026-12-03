using Unity.Mathematics;

namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class C2M_SubmitQuestHandler : MessageLocationHandler<Unit, C2M_SubmitQuest, M2C_SubmitQuest>
    {
        protected override async ETTask Run(Unit unit, C2M_SubmitQuest request, M2C_SubmitQuest response)
        {
            if (request.QuestId < int.MinValue || request.QuestId > int.MaxValue)
            {
                response.Error = TextConstDefine.Quest_NotFinish;
                return;
            }
            QuestComponent questComponent = unit.GetComponent<QuestComponent>();
            int questId = (int)request.QuestId;
            if (questComponent.FinishedQuests.Contains(questId))
            {
                return;
            }

            Quest quest = questComponent.GetQuest(request.QuestId);
            if (quest == null)
            {
                response.Error = TextConstDefine.Quest_NotFinish;
                Log.Warning($"submit not found quest: {request.QuestId}");
                return;
            }


            QuestConfig questConfig = quest.GetConfig();
            
            // 判断NPC是否存在
            Unit npc = unit.GetParent<UnitComponent>().Get(questConfig.SubmitNPC);
            if (npc == null)
            {
                response.Error = TextConstDefine.Quest_NotFoundNPC;
                return;
            }
            
            // NPC距离
            if (math.distance(unit.Position, npc.Position) > 10f)
            {
                response.Error = TextConstDefine.Quest_NPCTooFar;
                return;
            }
            
            // 检查任务是否可以提交
            if (!quest.CanSubmit())
            {
                response.Error = TextConstDefine.Quest_NotFinish;
                return;
            }
            

            if (unit.GetComponent<MapWriterComponent>() != null)
            {
                EntityRef<Unit> unitRef = unit;
                await MapRoleProgressStore.FinishQuest(unit, questId);
                unit = unitRef;
                if (unit == null) return;
            }

            QuestHelper.SubmitQuest(unit, questId);
        }
    }
}