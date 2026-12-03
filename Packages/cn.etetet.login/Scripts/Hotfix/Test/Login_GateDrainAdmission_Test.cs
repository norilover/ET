using ET.Server;

namespace ET.Test
{
    public class Login_GateDrainAdmission_Test : ATestHandler
    {
        public override async ETTask<int> Handle(TestContext context)
        {
            await using TestFiberScope scope = await TestFiberScope.Create(context.Fiber, SceneType.TestEmpty, nameof(Login_GateDrainAdmission_Test));
            Scene root = scope.TestFiber.Root;
            root.AddComponent<TimerComponent>();
            root.AddComponent<PlayerComponent>();
            GateSessionKeyComponent tickets = root.AddComponent<GateSessionKeyComponent>();
            tickets.Capacity = 1;
            if (GateAdmission.CanReserve(root, "new")) return 1;
            tickets.RouteValidUntil = long.MaxValue;
            using (var first = GateAdmission.Track(tickets, reservation: true))
            {
                if (!GateAdmission.CanReserve(root, "first")) return 2;
                using (var second = GateAdmission.Track(tickets, reservation: true))
                {
                    if (GateAdmission.CanReserve(root, "second")) return 3;
                }
                tickets.Add(11, "first");
            }
            tickets.IsDraining = true;
            if (GateAdmission.CanReserve(root, "new")) return 4;
            if (!GateAdmission.CanReserve(root, "first")) return 5;
            using (var redeem = GateAdmission.Track(tickets))
            {
                if (tickets.Take(11) != "first") return 6;
                if (GateAdmission.Metadata(root, "endpoint")["GateDrained"] != "0") return 7;
            }
            if (GateAdmission.Metadata(root, "endpoint")["GateDrained"] != "1") return 8;
            var declared = new StringKV { { GateSessionKeyComponent.FreeMetadata, "4" } };
            if (!GateAdmission.TryGetNewLoginCapacity(declared, out int known) || known != 4) return 9;
            if (!GateAdmission.TryGetNewLoginCapacity(new StringKV(), out int legacy) || legacy >= known) return 10;
            declared[GateSessionKeyComponent.FreeMetadata] = "0";
            if (GateAdmission.TryGetNewLoginCapacity(declared, out _)) return 11;
            return ErrorCode.ERR_Success;
        }
    }
}
