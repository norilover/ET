namespace ET.Server
{
    [MessageSessionHandler(SceneType.Gate)]
    public class C2G_LogoutHandler : MessageSessionHandler<C2G_Logout, G2C_Logout>
    {
        protected override async ETTask Run(Session session, C2G_Logout request, G2C_Logout response)
        {
            using var pending = GateAdmission.Track(session.Root().GetComponent<GateSessionKeyComponent>());
            if (!GateSessionOwnership.IsCurrent(session)) { response.Error = ErrorCode.ERR_Cancel; return; }
            EntityRef<Session> sessionRef = session;
            EntityRef<Scene> rootRef = session.Root();
            var login = session.GetComponent<SessionPlayerComponent>();
            long epoch = login.SessionEpoch;
            string account = login.Player.Account;
            long id = login.Player.Id;
            using var guard = await session.Root().CoroutineLockComponent.Wait(CoroutineLockType.GateEnterMap, id);
            session = sessionRef;
            if (!GateSessionOwnership.IsCurrent(session)) { response.Error = ErrorCode.ERR_Cancel; return; }
            await LogoutHelper.Logout(session.GetComponent<SessionPlayerComponent>().Player);
            session = sessionRef;
            if (!GateSessionOwnership.IsCurrent(session)) { response.Error = ErrorCode.ERR_Cancel; return; }
            if (epoch != 0)
            {
                Scene root = rootRef;
                await GateSessionOwnership.Relinquish(root, account, epoch);
                session = sessionRef;
                if (session == null) return;
                var owner = session.GetComponent<SessionPlayerComponent>()?.Player?.GetComponent<PlayerSessionComponent>();
                if (owner?.Session == session && owner.SessionEpoch == epoch) owner.LeaseDeadline = 0;
            }
            CloseAfterReply(session).Coroutine();
        }

        private static async ETTask CloseAfterReply(Session session)
        {
            EntityRef<Session> sessionRef = session;
            await session.Fiber().WaitFrameFinish();
            session = sessionRef;
            session?.Dispose();
        }
    }
}
