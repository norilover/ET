namespace ET.Server
{
    public static class LogoutHelper
    {
        public static async ETTask Logout(Player player)
        {
            long id = player.Id;
            var binding = player.GetComponent<PlayerSessionComponent>();
            var logout = G2Map_Logout.Create();
            logout.SessionEpoch = binding.SessionEpoch;
            logout.GateActorId = binding.GetActorId();
            EntityRef<Scene> rootRef = player.Root();
            ActorId actor = await player.Root().GetComponent<LocationProxyComponent>().Get(LocationType.Unit, id);
            if (actor == default) return; // The player may log out before their first map entry.
            Scene root = rootRef;
            if (root == null) throw new RpcException(ErrorCode.ERR_Cancel, "Gate stopped during logout");
            var response = await root.GetComponent<MessageSender>().Call(actor, logout, false);
            if (response.Error != ErrorCode.ERR_Success) throw new RpcException(response.Error, response.Message);
        }
    }
}
