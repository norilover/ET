using System;

namespace ET.Client
{
    public static partial class EnterMapHelper
    {
        public static async ETTask EnterMapAsync(Scene root)
        {
            ClientSenderComponent sender = root.GetComponent<ClientSenderComponent>();
            EntityRef<ClientSenderComponent> senderRef = sender;
            EntityRef<Scene> rootRef = root;
            long netFiberId = sender.fiberId;
            sender.EnterRequested = true;
            sender.MapSnapshotApplied = false;
            var response = (G2C_EnterMap)await sender.Call(C2G_EnterMap.Create());
            if (response.Error != ErrorCode.ERR_Success)
            {
                throw new RpcException(response.Error, response.Message);
            }

            sender = senderRef;
            if (sender == null || sender.fiberId != netFiberId)
            {
                throw new RpcException(ErrorCode.ERR_Cancel, "connection changed during map entry");
            }
            root = rootRef;
            if (!sender.MapSnapshotApplied)
            {
                var finished = await root.GetComponent<ObjectWait>().Wait<Wait_SceneChangeFinish>()
                    .TimeoutAsync(ClientSenderComponent.SnapshotTimeoutMs);
                if (finished.Error != WaitTypeError.Success)
                {
                    throw new RpcException(ErrorCode.ERR_Timeout, "map snapshot was not applied");
                }
            }
            sender = senderRef;
            if (sender == null || sender.fiberId != netFiberId || !sender.MapSnapshotApplied)
            {
                throw new RpcException(ErrorCode.ERR_Cancel, "map entry superseded");
            }
            root = rootRef;
            EventSystem.Instance.Publish(root, new EnterMapFinish());
        }
    }
}
