using System;

namespace ET.Client
{
    [MessageHandler(SceneType.All)]
    public class NetClient2Main_SessionDisposeHandler: MessageHandler<Scene, NetClient2Main_SessionDispose>
    {
        protected override async ETTask Run(Scene root, NetClient2Main_SessionDispose message)
        {
            ClientSenderComponent sender = root.GetComponent<ClientSenderComponent>();
            if (sender == null || sender.fiberId != message.NetFiberId)
            {
                return;
            }
            sender.ConnectionLost = true;
            root.GetComponent<ObjectWait>()?.Notify(new Wait_SceneChangeFinish { Error = WaitTypeError.Cancel });
            if (sender.Recovering || sender.LoginAddress == null)
            {
                return;
            }

            if (!IsRetryableDisconnect(message.Error))
            {
                await EventSystem.Instance.PublishAsync(root, new LoginRequired());
                return;
            }
            sender.Recovering = true;
            bool loginConfirmed = false;
            EntityRef<ClientSenderComponent> senderRef = sender;
            EntityRef<Scene> rootRef = root;
            long expectedRole = root.GetComponent<PlayerComponent>().MyId;
            long attemptId = OperationIdGenerator.NewId();
            try
            {
                for (int attempt = 0; attempt < ClientSenderComponent.RecoveryAttempts; ++attempt)
                {
                    root = rootRef;
                    if (root == null) return;
                    await root.TimerComponent.WaitAsync(ClientSenderComponent.RecoveryRetryMs);
                    sender = senderRef;
                    if (sender == null) return;
                    try
                    {
                        if (!loginConfirmed || sender.ConnectionLost)
                        {
                            if (loginConfirmed) attemptId = OperationIdGenerator.NewId();
                            loginConfirmed = false;
                            sender.ConnectionLost = false;
                            long role = await sender.LoginAsync(sender.LoginAddress, sender.LoginAccount, sender.LoginPassword, attemptId);
                            sender = senderRef;
                            if (sender == null) return;
                            if (role != expectedRole)
                            {
                                throw new RpcException(ErrorCode.ERR_Cancel, "reconnect returned a different role");
                            }
                            loginConfirmed = true;
                            if (sender.ConnectionLost) continue;
                        }
                        if (sender.EnterRequested)
                        {
                            root = rootRef;
                            await EnterMapHelper.EnterMapAsync(root);
                        }
                        return;
                    }
                    catch (RpcException ex) when (!IsRetryableDisconnect(ex.Error) && ex.Error != ErrorCode.ERR_GateLoginUnavailable &&
                            ex.Error != ErrorCode.ERR_ConnectGateKeyError && ex.Error != ErrorCode.ERR_Timeout &&
                            ex.Error != ErrorCode.ERR_MessageTimeout && ex.Error != ErrorCode.ERR_NotFoundActor &&
                            ex.Error != ErrorCode.ERR_LocationGetRetry && ex.Error != ErrorCode.ERR_LocationPrimaryUnavailable)
                    {
                        Log.Warning($"role reconnect stopped: {ex.Error}");
                        break;
                    }
                    catch (Exception ex)
                    {
                        Log.Warning($"role reconnect attempt {attempt + 1} failed: {ex.Message}");
                    }
                }
                sender = senderRef;
                if (sender != null)
                {
                    await sender.CloseConnection();
                    root = rootRef;
                    sender = senderRef;
                    if (root != null && sender != null) await EventSystem.Instance.PublishAsync(root, new LoginRequired());
                }
            }
            finally
            {
                sender = senderRef;
                if (sender != null) sender.Recovering = false;
            }
        }

        private static bool IsRetryableDisconnect(int error)
        {
            return error == ErrorCode.ERR_SessionSendOrRecvTimeout || NetworkHelper.IsTransientTransportError(error);
        }
    }
}
