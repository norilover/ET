using ET.Server;

namespace ET.Test
{
    public class Login_SingleUseGateTicket_Test : ATestHandler
    {
        public override async ETTask<int> Handle(TestContext context)
        {
            await using TestFiberScope scope = await TestFiberScope.Create(context.Fiber, SceneType.TestEmpty, nameof(Login_SingleUseGateTicket_Test));
            scope.TestFiber.Root.AddComponent<TimerComponent>();
            GateSessionKeyComponent tickets = scope.TestFiber.Root.AddComponent<GateSessionKeyComponent>();
            tickets.Add(31, "account");
            if (tickets.Take(31) != "account") return 1;
            if (tickets.Take(31) != null) return 2;
            return ErrorCode.ERR_Success;
        }
    }
}