using ET.Server;

namespace ET.Test
{
    public class Transfer_SessionFence_Test : ATestHandler
    {
        public override async ETTask<int> Handle(TestContext context)
        {
            ActorId gateA = new(default, new FiberInstanceId(11, 1));
            ActorId gateB = new(default, new FiberInstanceId(12, 1));
            if (!UnitGateBinding.CanBind(gateA, 1, gateB, 2)) return 1;
            if (!UnitGateBinding.CanBind(gateB, 2, gateB, 2)) return 2;
            if (UnitGateBinding.CanBind(gateB, 2, gateA, 2)) return 3;
            if (UnitGateBinding.CanBind(gateB, 2, gateA, 1)) return 4;
            if (UnitGateBinding.CanBind(gateB, 2, default, 3)) return 5;
            await ETTask.CompletedTask;
            return ErrorCode.ERR_Success;
        }
    }
}
