using System;
using System.Threading.Tasks;

namespace ET.Client
{
    [EntitySystemOf(typeof(ClientSenderComponent))]
    public static partial class ClientSenderComponentSystem
    {
        [EntitySystem]
        private static void Awake(this ClientSenderComponent self)
        {

        }
        
        [EntitySystem]
        private static void Destroy(this ClientSenderComponent self)
        {
            self.LoginPassword = null;
            self.CloseConnection().Coroutine();
        }

        public static async ETTask CloseConnection(this ClientSenderComponent self)
        {
            if (self.fiberId == 0)
            {
                return;
            }

            long fiberId = self.fiberId;
            self.fiberId = 0;
            await self.Fiber().RemoveFiber(fiberId);
        }

        public static async ETTask DisposeAsync(this ClientSenderComponent self)
        {
            EntityRef<ClientSenderComponent> selfRef = self;
            await self.CloseConnection();
            self = selfRef;
            self?.Dispose();
        }

        public static async ETTask<long> LoginAsync(this ClientSenderComponent self, string address, string account, string password, long loginAttemptId = 0)
        {
            EntityRef<ClientSenderComponent> selfRef = self;
            if (string.IsNullOrWhiteSpace(address))
            {
                throw new Exception("router manager address is empty.");
            }

            await self.CloseConnection();
            self = selfRef;
            if (self == null)
            {
                throw new RpcException(ErrorCode.ERR_Cancel, "login cancelled");
            }
            Fiber owner = self.Fiber();
            long netFiberId = await owner.CreateFiber(SchedulerType.ThreadPool, IdGenerater.Instance.GenerateId(), SceneType.NetClient, "NetClient");
            self = selfRef;
            if (self == null)
            {
                await owner.RemoveFiber(netFiberId);
                throw new RpcException(ErrorCode.ERR_Cancel, "login cancelled");
            }
            self.fiberId = netFiberId;
            self.FiberInstanceId = new FiberInstanceId(self.fiberId);

            Main2NetClient_Login main2NetClientLogin = Main2NetClient_Login.Create();
            main2NetClientLogin.OwnerFiberId = self.Fiber().Id;
            main2NetClientLogin.Account = account;
            main2NetClientLogin.Password = password;
            main2NetClientLogin.LoginAttemptId = loginAttemptId == 0 ? OperationIdGenerator.NewId() : loginAttemptId;
            main2NetClientLogin.Address = address;
            
            try
            {
                using NetClient2Main_Login response = (NetClient2Main_Login)await self.Root().GetComponent<ProcessInnerSender>().Call(self.FiberInstanceId, main2NetClientLogin);
                if (response.Error != ErrorCode.ERR_Success)
                {
                    throw new RpcException(response.Error, response.Message);
                }

                self = selfRef;
                if (self == null || self.fiberId != netFiberId)
                {
                    throw new RpcException(ErrorCode.ERR_Cancel, "login cancelled");
                }

                self.LoginAddress = address;
                self.LoginAccount = account;
                self.LoginPassword = password;
                return response.PlayerId;
            }
            catch
            {
                self = selfRef;
                if (self != null && self.fiberId == netFiberId)
                {
                    await self.CloseConnection();
                }
                throw;
            }
        }

        public static void Send(this ClientSenderComponent self, IMessage message)
        {
            A2NetClient_Message a2NetClientMessage = A2NetClient_Message.Create();
            a2NetClientMessage.MessageObject = message;
            self.Root().GetComponent<ProcessInnerSender>().Send(self.FiberInstanceId, a2NetClientMessage);
        }

        public static async ETTask<IResponse> Call(this ClientSenderComponent self, IRequest request, bool needException = true)
        {
            if (request is IPersistentOperation operation && operation.OperationId == 0)
            {
                operation.OperationId = OperationIdGenerator.NewId();
            }
            A2NetClient_Request a2NetClientRequest = A2NetClient_Request.Create();
            a2NetClientRequest.MessageObject = request;
            
            using A2NetClient_Response a2NetClientResponse = await self.Root().GetComponent<ProcessInnerSender>().Call(self.FiberInstanceId, a2NetClientRequest) as A2NetClient_Response;
            IResponse response = a2NetClientResponse.MessageObject;
            
            if (response.Error == ErrorCode.ERR_MessageTimeout)
            {
                throw new RpcException(response.Error, $"Rpc error: request, 注意Actor消息超时，请注意查看是否死锁或者没有reply: {request}, response: {response}");
            }

            if (needException && ErrorCode.IsRpcNeedThrowException(response.Error))
            {
                throw new RpcException(response.Error, $"Rpc error: {request}, response: {response}");
            }
            return response;
        }

    }
}
