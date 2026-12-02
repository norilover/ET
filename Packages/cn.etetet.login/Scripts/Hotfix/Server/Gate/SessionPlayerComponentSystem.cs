namespace ET.Server
{
    [EntitySystemOf(typeof(SessionPlayerComponent))]
    public static partial class SessionPlayerComponentSystem
    {
        [EntitySystem]
        private static void Destroy(this SessionPlayerComponent self)
        {
            Scene gate = self.Root();
            Player player = self.Player;
            if (gate == null || gate.IsDisposed || player == null)
            {
                return;
            }

            if (player.GetComponent<GateMapComponent>() != null)
            {
                gate.GetComponent<PlayerComponent>().RetireLogin(player);
                return;
            }
            player.AddComponent<WaitLogoutComponent>();
        }

        [EntitySystem]
        private static void Awake(this SessionPlayerComponent self)
        {
        }
    }
}
