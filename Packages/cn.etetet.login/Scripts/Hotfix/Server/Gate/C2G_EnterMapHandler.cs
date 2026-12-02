namespace ET.Server
{
    [MessageSessionHandler(SceneType.Gate)]
    public class C2G_EnterMapHandler : MessageSessionHandler<C2G_EnterMap, G2C_EnterMap>
    {
        protected override async ETTask Run(Session session, C2G_EnterMap request, G2C_EnterMap response)
        {
            Player player = session.GetComponent<SessionPlayerComponent>().Player;
            response.MyId = player.Id;
            if (player.GetComponent<GateMapComponent>() == null)
            {
                player.AddComponent<GateMapComponent>();
                EnterMapAtFrameFinish(player).Coroutine();
            }
            await ETTask.CompletedTask;
        }

        private static async ETTask EnterMapAtFrameFinish(Player player)
        {
            Fiber gateFiber = player.Fiber();
            EntityRef<Player> playerRef = player;
            long unitId = player.Id;
            await gateFiber.WaitFrameFinish();
            player = playerRef;
            if (player == null)
            {
                return;
            }

            // 临时 Fiber 独立于 Player 的释放，在创建成功后始终由 finally 销毁。
            Fiber staging = null;
            try
            {
                staging = await gateFiber.CreateFiber(unitId, SceneType.Map, $"GateMap@{unitId}");
                player = playerRef;
                if (player == null)
                {
                    return;
                }
                G2Map_EnterMap enter = G2Map_EnterMap.Create();
                enter.PlayerId = unitId;
                enter.RoleId = player.RoleId;
                enter.Admission = player.Admission;
                enter.GateActorId = player.GetComponent<PlayerSessionComponent>().GetActorId();
                enter.MapName = "Map2";
                enter.MapId = 0;
                enter.UnitConfigId = 1001;

                await gateFiber.Root.GetComponent<MessageSender>().Call(staging.Root.GetActorId(), enter);
                player = playerRef;
                if (player == null)
                {
                    // 进图期间旧登录被销毁。只清理它自己的临时 UnitId。
                    await PlayerComponentSystem.LogoutUnit(gateFiber.Root, unitId);
                    return;
                }
                player.GetComponent<GateMapComponent>().Entered = true;
            }
            catch
            {
                player = playerRef;
                if (player != null)
                {
                    // 客户端已收到进图受理，只能以重新登录领取新代次并重建，而非复用可能已提交的旧入场。
                    player.GetComponent<PlayerSessionComponent>().Session?.Dispose();
                }
                throw;
            }
            finally
            {
                if (staging != null)
                {
                    await gateFiber.RemoveFiber(staging.Id);
                }
            }
        }
    }
}
