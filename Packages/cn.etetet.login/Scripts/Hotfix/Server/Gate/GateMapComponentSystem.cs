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

        public static async ETTask Create(this GateMapComponent self, long id)
        {
            EntityRef<GateMapComponent> selfRef = self;
            Fiber owner = self.Fiber();
            Fiber map = await owner.CreateFiber(id, SceneType.Map, $"GateMap@{id}");
            self = selfRef;
            if (self == null)
            {
                await owner.RemoveFiber(map.Id);
                throw new RpcException(ErrorCode.ERR_Cancel, "Gate player disposed while creating staging map");
            }
            self.Fiber = map;
        }
    }
}