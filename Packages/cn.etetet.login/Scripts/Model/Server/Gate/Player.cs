namespace ET.Server
{
    [ChildOf(typeof(PlayerComponent))]
    public sealed class Player : Entity, IAwake<string>
    {
        public string Account { get; set; }
        // Id 是本次登录的路由键，RoleId 是跨登录不变的存档键。
        public long RoleId;
        public long Admission;
    }
}
