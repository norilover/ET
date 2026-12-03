using System.Collections.Generic;

namespace ET.Server
{
    [MessageSessionHandler(SceneType.Realm)]
    public class C2R_LoginHandler : MessageSessionHandler<C2R_Login, R2C_Login>
    {
        protected override async ETTask Run(Session session, C2R_Login request, R2C_Login response)
        {
            string account = request.Account;
            if (string.IsNullOrWhiteSpace(account))
            {
                response.Error = ErrorCode.ERR_ConnectGateKeyError;
                return;
            }

            Scene root = session.Root();
            EntityRef<Scene> rootRef = root;
            EntityRef<Session> sessionRef = session;
            long attempt = request.LoginAttemptId == 0 ? IdGenerater.Instance.GenerateId() : request.LoginAttemptId;
            string currentGate = null;
            if (root.GetComponent<DBManagerComponent>() != null)
            {
                if (!await RealmCredentials.Authenticate(root, account, request.Password))
                {
                    response.Error = ErrorCode.ERR_LoginCredentials;
                    response.Message = "Invalid login credentials.";
                    return;
                }
                root = rootRef;
                if (root == null) return;
                currentGate = await GateSessionOwnership.FindLiveGate(root, account);
            }

            root = rootRef;
            if (root == null) return;
            List<ServiceInfo> gates = root.GetComponent<ServiceDiscoveryProxy>().GetBySceneTypeAndZone(SceneType.Gate, root.Zone());
            var candidates = new List<(ActorId Actor, string Name, string Address, int Free, ulong Rank)>();
            foreach (ServiceInfo gate in gates)
            {
                // 旧 Gate 未上报容量，只在已申报名额的候选都未受理时使用。
                if (gate.Metadata.TryGetValue(GateSessionKeyComponent.ReadyMetadata, out string ready) && ready != "1") continue;
                int free = 0;
                if (currentGate != null)
                {
                    if (gate.SceneName != currentGate) continue;
                }
                else if (!GateAdmission.TryGetNewLoginCapacity(gate.Metadata, out free)) continue;
                ulong rank = unchecked((ulong)(account + "/" + gate.SceneName).GetLongHashCode());
                candidates.Add((gate.ActorId, gate.SceneName, gate.Metadata[ServiceMetaKey.InnerIPOuterPort], free, rank));
            }

            candidates.Sort((left, right) => left.Free != right.Free
                    ? right.Free.CompareTo(left.Free) : right.Rank.CompareTo(left.Rank));
            foreach (var gate in candidates)
            {
                root = rootRef;
                if (root == null) return;
                G2R_GetLoginKey ticket;
                bool uncertain = false;
                try
                {
                    ticket = await Issue(root, gate.Actor, account, attempt);
                }
                catch (RpcException ex) when (ex.Error == ErrorCode.ERR_MessageTimeout || ex.Error == ErrorCode.ERR_Timeout)
                {
                    uncertain = true;
                    root = rootRef;
                    if (root == null || root.GetComponent<DBManagerComponent>() == null) throw;
                    var prepared = await GateSessionOwnership.PreparedTicket(root, account, attempt);
                    root = rootRef;
                    if (root == null || prepared == null || prepared["Gate"].AsString != gate.Name) throw;
                    ticket = await Issue(root, gate.Actor, account, attempt);
                }
                if (!uncertain && ticket.Error == ErrorCode.ERR_GateLoginUnavailable) continue;
                response.Error = ticket.Error;
                response.Message = ticket.Message;
                if (ticket.Error != ErrorCode.ERR_Success) return;
                response.Address = gate.Address;
                response.Key = ticket.Key;
                response.GateId = ticket.GateId;
                session = sessionRef;
                if (session != null) CloseSession(session).Coroutine();
                return;
            }
            response.Error = ErrorCode.ERR_GateLoginUnavailable;
            response.Message = "No eligible gate has a free login slot.";
        }

        private static async ETTask<G2R_GetLoginKey> Issue(Scene root, ActorId gate, string account, long attempt)
        {
            var issue = R2G_GetLoginKey.Create();
            issue.Account = account;
            issue.LoginAttemptId = attempt;
            return (G2R_GetLoginKey)await root.GetComponent<MessageSender>().Call(gate, issue, false);
        }

        private static async ETTask CloseSession(Session session)
        {
            EntityRef<Session> sessionRef = session;
            await session.Root().TimerComponent.WaitAsync(1000);
            session = sessionRef;
            session?.Dispose();
        }
    }
}