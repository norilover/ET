namespace ET.Server
{
    public static partial class PlayerComponentSystem
    {
        public static void Add(this PlayerComponent self, Player player)
        {
            self.dictionary.Add(player.Account, player);
        }

        public static void Remove(this PlayerComponent self, Player player)
        {
            if (self.GetByAccount(player.Account) == player)
            {
                self.dictionary.Remove(player.Account);
            }
            player.Dispose();
        }

        public static void RetireLogin(this PlayerComponent self, Player player)
        {
            Scene gate = self.Root();
            long unitId = player.Id;
            bool entered = player.GetComponent<GateMapComponent>()?.Entered == true;
            self.Remove(player);
            if (entered)
            {
                LogoutUnit(gate, unitId).Coroutine();
            }
        }

        public static async ETTask LogoutUnit(Scene gate, long unitId)
        {
            await gate.GetComponent<MessageLocationSenderComponent>().Get(LocationType.Unit)
                    .Call(unitId, G2Map_Logout.Create());
        }

        public static Player GetByAccount(this PlayerComponent self, string account)
        {
            self.dictionary.TryGetValue(account, out EntityRef<Player> player);
            return player;
        }
    }
}
