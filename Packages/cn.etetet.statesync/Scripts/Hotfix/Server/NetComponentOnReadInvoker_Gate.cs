using System;

namespace ET.Server
{
    [Invoke(SceneType.Gate)]
    public class NetComponentOnReadInvoker_Gate: AInvokeHandler<NetComponentOnRead>
    {
        public override void Handle(NetComponentOnRead args)
        {
            HandleAsync(args).Coroutine();
        }

        private async ETTask HandleAsync(NetComponentOnRead args)
        {
            Session session = args.Session;
            object message = args.Message;
            if (message is not C2G_Ping && message is not C2G_LoginGate && !GateSessionOwnership.IsCurrent(session))
            {
                if (message is IRequest rejected)
                {
                    session.Send(MessageHelper.CreateResponse(message.GetType(), rejected.RpcId, ErrorCode.ERR_Cancel));
                }
                return;
            }
            if (!session.GetComponent<MessageStatisticsComponent>().Check(message.GetType(), 20))
            {
                session.Error = ErrorCode.ERR_MessageCountTooMany;
                session.Dispose();
                return;
            }

            if (message is ISessionMessage)
            {
                MessageSessionDispatcher.Instance.Handle(session, message);
                return;
            }
            if (message is not ILocationRequest request)
            {
                if (message is not IMessage)
                {
                    throw new Exception($"not found handler: {message}");
                }
                return;
            }

            using var pending = GateAdmission.Track(session.Root().GetComponent<GateSessionKeyComponent>());
            Player player = session.GetComponent<SessionPlayerComponent>().Player;
            PlayerSessionComponent binding = player.GetComponent<PlayerSessionComponent>();
            Type requestType = request.GetType();
            int rpcId = request.RpcId;
            bool needsReply = message is not ILocationMessage;
            EntityRef<Session> sessionRef = session;
            MessageLocationSenderOneType sender = session.Root().GetComponent<MessageLocationSenderComponent>().Get(LocationType.Unit);
            IResponse response;
            try
            {
                G2Map_SessionInput input = G2Map_SessionInput.Create();
                input.GateActorId = binding.GetActorId();
                input.SessionEpoch = binding.SessionEpoch;
                input.Opcode = OpcodeType.Instance.GetOpcode(requestType);
                input.Payload = MessageSerializeHelper.Serialize((MessageObject)message);
                response = await sender.Call(player.Id, input);
                if (!needsReply)
                {
                    return;
                }

                // 路由尚未就绪时框架按外层请求返回错误；客户端等待的是原玩法的响应类型。
                if (response is MessageResponse)
                {
                    response = MessageHelper.CreateResponse(requestType, rpcId, response.Error);
                }
            }
            catch (RpcException e)
            {
                if (!needsReply)
                {
                    return;
                }
                response = MessageHelper.CreateResponse(requestType, rpcId, e.Error);
            }

            session = sessionRef;
            if (session != null && GateSessionOwnership.IsCurrent(session))
            {
                response.RpcId = rpcId;
                session.Send(response);
            }
        }
    }
}
