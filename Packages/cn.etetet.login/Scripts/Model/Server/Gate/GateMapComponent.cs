namespace ET.Server
{
    [ComponentOf(typeof(Player))]
    public class GateMapComponent: Entity, IAwake, IDestroy
    {
        // 存在时进图已受理。目标地图确认完成后才允许正常登出清理。
        public bool Entered;
    }
}
