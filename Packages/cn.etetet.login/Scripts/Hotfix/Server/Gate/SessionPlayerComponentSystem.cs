namespace ET.Server
{
    [EntitySystemOf(typeof(SessionPlayerComponent))]
    public static partial class SessionPlayerComponentSystem
    {
        [EntitySystem]
        private static void Destroy(this SessionPlayerComponent self)
        {
            Scene root = self.Root();
            if (root == null || root.IsDisposed || root.GetComponent<GateSessionKeyComponent>() == null)
            {
                return;
            }

            Player player = self.Player;
            if (player == null)
            {
                return;
            }

            PlayerSessionComponent owner = player.GetComponent<PlayerSessionComponent>();
            if (owner == null || owner.SessionEpoch != self.SessionEpoch || (owner.Session != null && owner.Session != self.GetParent<Session>()))
            {
                return;
            }
            owner.Session = null;
            if (player.GetComponent<WaitLogoutComponent>() == null)
            {
                WaitLogoutComponent wait = player.AddComponent<WaitLogoutComponent>();
                FinishDisconnect(root, player, wait, owner.SessionEpoch).Coroutine();
            }
        }
        
        private static async ETTask FinishDisconnect(Scene root, Player player, WaitLogoutComponent wait, long epoch)
        {
            EntityRef<Scene> rootRef = root;
            EntityRef<WaitLogoutComponent> waitRef = wait;
            EntityRef<Player> playerRef = player;
            string account = player.Account;
            await GateSessionOwnership.ReleaseDisconnected(root, account, epoch);
            // 保留短期内存对象供仍在处理的旧请求退出；释放租约后地图自行维护断线宽限。
            root = rootRef;
            if (root == null) return;
            await root.TimerComponent.WaitAsync(GateSessionKeyComponent.OfflineGraceMilliseconds);
            root = rootRef;
            wait = waitRef;
            player = playerRef;
            PlayerSessionComponent owner = player?.GetComponent<PlayerSessionComponent>();
            if (root != null && wait != null && owner != null && owner.Session == null && owner.SessionEpoch == epoch)
                root.GetComponent<PlayerComponent>().Remove(player);
        }

        [EntitySystem]
        private static void Awake(this SessionPlayerComponent self)
        {

        }
    }
}