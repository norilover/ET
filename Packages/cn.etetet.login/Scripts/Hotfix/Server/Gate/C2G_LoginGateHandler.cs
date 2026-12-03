namespace ET.Server
{
    [MessageSessionHandler(SceneType.Gate)]
    public class C2G_LoginGateHandler : MessageSessionHandler<C2G_LoginGate, G2C_LoginGate>
    {
        protected override async ETTask Run(Session session, C2G_LoginGate request, G2C_LoginGate response)
        {
            Scene root = session.Root();
            using var pending = GateAdmission.Track(root.GetComponent<GateSessionKeyComponent>(), reservation: true);
            SessionPlayerComponent existing = session.GetComponent<SessionPlayerComponent>();
            if (existing != null)
            {
                if (existing.LoginKey == request.Key && GateSessionOwnership.IsCurrent(session)) response.PlayerId = existing.Player.Id;
                else response.Error = ErrorCode.ERR_ConnectGateKeyError;
                return;
            }
            string account = root.GetComponent<GateSessionKeyComponent>().Take(request.Key);
            if (account == null)
            {
                response.Error = ErrorCode.ERR_ConnectGateKeyError;
                return;
            }

            EntityRef<Session> sessionRef = session;
            EntityRef<Scene> rootRef = root;
            long roleId = 0;
            long epoch = 0;
            long deadline = GateSessionOwnership.StartLeaseRequest();
            if (root.GetComponent<DBManagerComponent>() != null)
            {
                (roleId, epoch) = await GateSessionOwnership.Consume(root, account, request.Key);
                if (roleId == 0 || System.Diagnostics.Stopwatch.GetTimestamp() >= deadline)
                {
                    root = rootRef;
                    if (roleId != 0 && root != null) GateSessionOwnership.ReleaseDisconnected(root, account, epoch).Coroutine();
                    response.Error = ErrorCode.ERR_ConnectGateKeyError;
                    return;
                }
            }

            session = sessionRef;
            root = rootRef;
            if (session == null || root == null || session.GetComponent<SessionPlayerComponent>() != null)
            {
                if (epoch != 0 && root != null) GateSessionOwnership.ReleaseDisconnected(root, account, epoch).Coroutine();
                response.Error = ErrorCode.ERR_ConnectGateKeyError;
                return;
            }
            PlayerComponent players = root.GetComponent<PlayerComponent>();
            Player player = players.GetByAccount(account);
            if (player == null)
            {
                long id = roleId == 0 ? IdGenerater.Instance.GenerateId() : roleId;
                player = players.AddChildWithId<Player, string>(id, account);
                players.Add(player);
                player.AddComponent<PlayerSessionComponent>().AddComponent<MailBoxComponent, int>(MailBoxType.GateSession);
            }

            PlayerSessionComponent owner = player.GetComponent<PlayerSessionComponent>();
            if (roleId != 0 && (player.Id != roleId || owner.SessionEpoch >= epoch))
            {
                response.Error = ErrorCode.ERR_ConnectGateKeyError;
                return;
            }

            Session old = owner.Session;
            player.RemoveComponent<WaitLogoutComponent>();
            SessionPlayerComponent binding = session.AddComponent<SessionPlayerComponent>();
            binding.Player = player;
            binding.LoginKey = request.Key;
            binding.SessionEpoch = epoch;
            owner.SessionEpoch = epoch;
            owner.LeaseDeadline = deadline;
            owner.Session = session;
            old?.Dispose();
            session.RemoveComponent<SessionAcceptTimeoutComponent>();
            response.PlayerId = player.Id;
            if (epoch != 0) GateSessionOwnership.Renew(root, session, account, epoch).Coroutine();
        }
    }
}