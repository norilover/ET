namespace ET.Server
{
    public static partial class GateSessionKeyComponentSystem
    {
        public static void Add(this GateSessionKeyComponent self, long key, string account)
        {
            self.sessionKey.Add(key, account);
            self.TimeoutRemoveKey(key).Coroutine();
        }

        public static string Get(this GateSessionKeyComponent self, long key)
        {
            string account = null;
            self.sessionKey.TryGetValue(key, out account);
            return account;
        }

        public static string Take(this GateSessionKeyComponent self, long key)
        {
            string account = self.Get(key);
            self.sessionKey.Remove(key);
            return account;
        }

        public static void Remove(this GateSessionKeyComponent self, long key)
        {
            self.sessionKey.Remove(key);
        }

        private static async ETTask TimeoutRemoveKey(this GateSessionKeyComponent self, long key)
        {
            EntityRef<GateSessionKeyComponent> selfRef = self;
            await self.Root().TimerComponent.WaitAsync(GateSessionKeyComponent.TicketMilliseconds);
            self = selfRef;
            self?.sessionKey.Remove(key);
        }
    }
}