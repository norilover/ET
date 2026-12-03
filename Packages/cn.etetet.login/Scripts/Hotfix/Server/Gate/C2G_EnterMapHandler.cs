namespace ET.Server
{
    [MessageSessionHandler(SceneType.Gate)]
    public class C2G_EnterMapHandler : MessageSessionHandler<C2G_EnterMap, G2C_EnterMap>
    {
        protected override async ETTask Run(Session session, C2G_EnterMap request, G2C_EnterMap response)
        {
            using var pending = GateAdmission.Track(session.Root().GetComponent<GateSessionKeyComponent>());
            if (!GateSessionOwnership.IsCurrent(session))
            {
                response.Error = ErrorCode.ERR_Cancel;
                return;
            }

            EntityRef<Session> sessionRef = session;
            long playerId = session.GetComponent<SessionPlayerComponent>().Player.Id;
            using var entryLock = await session.Root().CoroutineLockComponent.Wait(CoroutineLockType.GateEnterMap, playerId);
            session = sessionRef;
            if (!GateSessionOwnership.IsCurrent(session))
            {
                response.Error = ErrorCode.ERR_Cancel;
                return;
            }

            Player player = session.GetComponent<SessionPlayerComponent>().Player;
            EntityRef<Player> playerRef = player;
            PlayerSessionComponent binding = player.GetComponent<PlayerSessionComponent>();
            long epoch = binding.SessionEpoch;
            ActorId gateActor = binding.GetActorId();
            ActorId failedActor = default;
            if (epoch > 0)
            {
                Map2Location_ResolveMove recovery = Map2Location_ResolveMove.Create();
                recovery.RoleId = playerId;
                recovery.SessionEpoch = epoch;
                recovery.CancelPrepared = true;
                var resolved = (Location2Map_ResolveMove)await session.Root().GetComponent<LocationProxyComponent>()
                        .CallPrimaryWithRetry(playerId, recovery);
                if (resolved.Error != ErrorCode.ERR_Success)
                {
                    response.Error = resolved.Error;
                    return;
                }
                session = sessionRef;
                if (!GateSessionOwnership.IsCurrent(session))
                {
                    response.Error = ErrorCode.ERR_Cancel;
                    return;
                }
                if (resolved.Committed && resolved.Source != default)
                {
                    M2M_ReleaseMoveSource release = M2M_ReleaseMoveSource.Create();
                    release.MoveId = resolved.MoveId;
                    session.Root().GetComponent<MessageSender>().Send(resolved.Source, release);
                }
                ActorId existing = await session.Root().GetComponent<LocationProxyComponent>().Get(LocationType.Unit, playerId);
                session = sessionRef;
                if (!GateSessionOwnership.IsCurrent(session))
                {
                    response.Error = ErrorCode.ERR_Cancel;
                    return;
                }
                if (existing != default)
                {
                    G2Map_RebindSession rebind = G2Map_RebindSession.Create();
                    rebind.SessionEpoch = epoch;
                    rebind.GateActorId = gateActor;
                    MessageLocationSenderOneType route = session.Root().GetComponent<MessageLocationSenderComponent>().Get(LocationType.Unit);
                    Map2G_RebindSession snapshot = null;
                    try
                    {
                        snapshot = (Map2G_RebindSession)await route.Call(playerId, rebind);
                    }
                    catch (RpcException e) when (e.Error != ErrorCode.ERR_Cancel)
                    {
                        // RPC 失败仅触发租约核查，不代表旧地图已经退出。
                        Log.Warning($"map rebind unavailable role={playerId} error={e.Error}");
                    }
                    session = sessionRef;
                    if (!GateSessionOwnership.IsCurrent(session))
                    {
                        response.Error = ErrorCode.ERR_Cancel;
                        return;
                    }
                    if (snapshot != null && snapshot.Error == ErrorCode.ERR_Success)
                    {
                        response.MyId = playerId;
                        return;
                    }
                    if (snapshot != null && snapshot.Error != ErrorCode.ERR_NotFoundActor && snapshot.Error != ErrorCode.ERR_Timeout)
                    {
                        response.Error = snapshot.Error;
                        return;
                    }
                    failedActor = existing;
                }
            }

            player = playerRef;
            if (player.GetComponent<GateMapComponent>() != null)
            {
                response.Error = ErrorCode.ERR_Cancel;
                return;
            }
            GateMapComponent staging = player.AddComponent<GateMapComponent>();
            EntityRef<GateMapComponent> stagingRef = staging;
            try
            {
                await staging.Create(playerId);
            }
            catch
            {
                player = playerRef;
                player?.RemoveComponent<GateMapComponent>();
                throw;
            }

            staging = stagingRef;
            response.MyId = playerId;
            if (epoch == 0)
            {
                EnterNewMap(playerRef, staging, gateActor, epoch, failedActor, true).Coroutine();
                return;
            }
            await EnterNewMap(playerRef, staging, gateActor, epoch, failedActor, false);
        }

        private static async ETTask EnterNewMap(EntityRef<Player> playerRef, GateMapComponent staging, ActorId gateActor,
                long epoch, ActorId failedActor, bool waitForReply)
        {
            Player player = playerRef;
            Fiber owner = player.Fiber();
            Fiber map = staging.Fiber;
            long playerId = player.Id;
            try
            {
                if (waitForReply)
                {
                    await owner.WaitFrameFinish();
                }
                player = playerRef;
                if (player == null || !GateSessionOwnership.IsCurrent(player.GetComponent<PlayerSessionComponent>().Session) ||
                    player.GetComponent<PlayerSessionComponent>().SessionEpoch != epoch)
                {
                    throw new RpcException(ErrorCode.ERR_Cancel, "Gate session changed before map entry");
                }
                G2Map_EnterMap enter = G2Map_EnterMap.Create();
                enter.PlayerId = playerId;
                enter.GateActorId = gateActor;
                enter.SessionEpoch = epoch;
                enter.FailedActor = failedActor;
                enter.MapName = "Map2";
                enter.UnitConfigId = 1001;
                Map2G_EnterMap result = (Map2G_EnterMap)await owner.Root.GetComponent<MessageSender>().Call(map.Root.GetActorId(), enter);
                if (result.Error != ErrorCode.ERR_Success)
                {
                    throw new RpcException(result.Error, result.Message);
                }
            }
            finally
            {
                await owner.RemoveFiber(map.Id);
                player = playerRef;
                player?.RemoveComponent<GateMapComponent>();
            }
        }
    }
}
