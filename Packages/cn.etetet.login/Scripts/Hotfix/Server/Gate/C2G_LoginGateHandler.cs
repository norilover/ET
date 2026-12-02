namespace ET.Server
{
    [MessageSessionHandler(SceneType.Gate)]
    public class C2G_LoginGateHandler : MessageSessionHandler<C2G_LoginGate, G2C_LoginGate>
    {
        protected override async ETTask Run(Session session, C2G_LoginGate request, G2C_LoginGate response)
        {
            SessionPlayerComponent binding = session.GetComponent<SessionPlayerComponent>();
            if (binding != null)
            {
                if (binding.LoginKey != request.Key)
                {
                    response.Error = ErrorCode.ERR_ConnectGateKeyError;
                    return;
                }
                response.PlayerId = binding.Player.Id;
                return;
            }

            Scene root = session.Root();
            GateSessionKeyComponent keys = root.GetComponent<GateSessionKeyComponent>();
            long loginKey = request.Key;
            string account = keys.Get(loginKey);
            if (account == null)
            {
                response.Error = ErrorCode.ERR_ConnectGateKeyError;
                return;
            }
            keys.Remove(loginKey);

            PlayerComponent players = root.GetComponent<PlayerComponent>();
            EntityRef<Session> sessionRef = session;
            EntityRef<PlayerComponent> playersRef = players;
            var grant = await AccountRoleHelper.Admit(players, account);
            session = sessionRef;
            players = playersRef;
            if (session == null || players == null)
            {
                return;
            }
            if (session.GetComponent<SessionPlayerComponent>() != null)
            {
                response.Error = ErrorCode.ERR_ConnectGateKeyError;
                return;
            }

            Player previous = players.GetByAccount(account);
            Player player = null;
            if (previous != null)
            {
                if (previous.Admission >= grant.Admission)
                {
                    response.Error = ErrorCode.ERR_ConnectGateKeyError;
                    return;
                }
                Session previousSession = previous.GetComponent<PlayerSessionComponent>().Session;
                if (previousSession != null)
                {
                    previousSession.GetComponent<SessionPlayerComponent>().Player = null;
                    previousSession.Dispose();
                }
                if (previous.GetComponent<GateMapComponent>() == null)
                {
                    // 尚未创建世界地图 Unit，可保留帧同步房间等登录上下文。
                    previous.RemoveComponent<WaitLogoutComponent>();
                    player = previous;
                }
                else
                {
                    players.RetireLogin(previous);
                }
            }

            if (player == null)
            {
                player = players.AddChild<Player, string>(account);
                players.Add(player);
                player.AddComponent<PlayerSessionComponent>()
                        .AddComponent<MailBoxComponent, int>(MailBoxType.GateSession);
            }
            player.RoleId = grant.RoleId;
            player.Admission = grant.Admission;
            PlayerSessionComponent owner = player.GetComponent<PlayerSessionComponent>();
            session.RemoveComponent<SessionAcceptTimeoutComponent>();
            binding = session.AddComponent<SessionPlayerComponent>();
            binding.Player = player;
            binding.LoginKey = loginKey;
            owner.Session = session;
            response.PlayerId = player.Id;
        }
    }
}
