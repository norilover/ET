using System;

namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class G2Map_SessionInputHandler : HandlerObject, IMHandler
    {
        public Type GetRequestType() => typeof(G2Map_SessionInput);
        public Type GetResponseType() => typeof(MessageResponse);

        public async ETTask Handle(Entity entity, long fromFiber, MessageObject message)
        {
            G2Map_SessionInput input = (G2Map_SessionInput)message;
            Unit unit = (Unit)entity;
            ProcessInnerSender sender = unit.Root().GetComponent<ProcessInnerSender>();
            EntityRef<ProcessInnerSender> senderRef = sender;
            int rpcId = input.RpcId;
            Type requestType = typeof(G2Map_SessionInput);
            try
            {
                if (input.Opcode < OpcodeRangeDefine.OuterMinOpcode || input.Opcode > OpcodeRangeDefine.OuterMaxOpcode)
                {
                    sender.Reply(fromFiber, MessageHelper.CreateResponse(requestType, rpcId, ErrorCode.ERR_Cancel));
                    return;
                }
                Type innerType = OpcodeType.Instance.GetType((ushort)input.Opcode);
                if (!typeof(ILocationRequest).IsAssignableFrom(innerType))
                {
                    sender.Reply(fromFiber, MessageHelper.CreateResponse(requestType, rpcId, ErrorCode.ERR_Cancel));
                    return;
                }
                requestType = innerType;
                UnitGateInfoComponent binding = unit.GetComponent<UnitGateInfoComponent>();
                var writer = unit.GetComponent<MapWriterComponent>();
                if (!MapInstanceLeaseHelper.CanServe(unit.Root()) || (writer != null && writer.PendingMove != 0) ||
                        binding == null || binding.SessionEpoch != input.SessionEpoch || binding.ActorId != input.GateActorId)
                {
                    sender.Reply(fromFiber, MessageHelper.CreateResponse(requestType, rpcId, ErrorCode.ERR_Cancel));
                    return;
                }

                // 原玩法 Handler 在相同的有序邮箱和 RPC 上返回自己的响应类型。
                MessageObject inner = MessageSerializeHelper.Deserialize(innerType, input.Payload, 0, input.Payload.Length);
                ((IRequest)inner).RpcId = rpcId;
                await MessageDispatcher.Instance.HandleAsync(unit, fromFiber, inner);
            }
            catch (Exception e)
            {
                Log.Error(e);
                sender = senderRef;
                sender?.Reply(fromFiber, MessageHelper.CreateResponse(requestType, rpcId, ErrorCode.ERR_RpcFail));
            }
        }
    }
}
