namespace ET.Server
{
    [EntitySystemOf(typeof(GateMapComponent))]
    public static partial class GateMapComponentSystem
    {
        [EntitySystem]
        private static void Destroy(this GateMapComponent self)
        {
        }

        [EntitySystem]
        private static void Awake(this GateMapComponent self)
        {
        }
    }
}
