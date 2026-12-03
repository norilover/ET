namespace ET.Server
{
    [MessageHandler(SceneType.Gate)]
    public class R2G_GetLoginKeyHandler : MessageHandler<Scene, R2G_GetLoginKey, G2R_GetLoginKey>
    {
        protected override async ETTask Run(Scene scene, R2G_GetLoginKey request, G2R_GetLoginKey response)
        {
            string account = request.Account;
            GateSessionKeyComponent tickets = scene.GetComponent<GateSessionKeyComponent>();
            using var pending = GateAdmission.Track(tickets, reservation: true);
            EntityRef<GateSessionKeyComponent> ticketsRef = tickets;
            long gateId = scene.Id;
            long key = GateSessionOwnership.NewTicket();
            if (!GateAdmission.CanReserve(scene, account))
            {
                // 超时丢失了第一次答复时，可以取回本实例原已签票，不会消耗新的名额。
                var prepared = scene.GetComponent<DBManagerComponent>() == null ? null :
                        await GateSessionOwnership.PreparedTicket(scene, account, request.LoginAttemptId, tickets.BootId);
                key = prepared == null ? 0 : prepared["Ticket"].AsInt64;
            }
            else if (scene.GetComponent<DBManagerComponent>() != null)
            {
                key = await GateSessionOwnership.Claim(scene, account, request.LoginAttemptId, key,
                        tickets.IsDraining || GateAdmission.IsDrainRequested(tickets));
            }
            else if (tickets.IsDraining && scene.GetComponent<PlayerComponent>().GetByAccount(account) == null)
            {
                key = 0;
            }
            tickets = ticketsRef;
            if (tickets == null || key == 0)
            {
                response.Error = ErrorCode.ERR_GateLoginUnavailable;
                response.Message = "Gate cannot issue this ticket.";
                return;
            }
            if (tickets.Get(key) == null) tickets.Add(key, account);
            response.Key = key;
            response.GateId = gateId;
        }
    }
}