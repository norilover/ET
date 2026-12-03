using System;
using System.Net;

namespace ET.Client
{
    public static partial class RouterHelper
    {
        // 注册router
        public static async ETTask<Session> CreateRouterSession(this NetComponent netComponent, IPEndPoint address, string account, string password)
        {
            EntityRef<NetComponent> netComponentRef = netComponent;
            uint localConn = (uint)(account.GetLongHashCode() ^ password.GetLongHashCode() ^ RandomGenerator.RandUInt32());
            (uint recvLocalConn, IPEndPoint routerAddress) = await GetRouterAddress(netComponent, address, localConn, 0);
            
            netComponent = netComponentRef;
            if (recvLocalConn == 0)
            {
                throw new Exception($"get router fail: {netComponent.Root().Id} {address}");
            }
            
            Log.Info($"get router: {recvLocalConn} {routerAddress}");

            Session routerSession = netComponent.Create(routerAddress, address, recvLocalConn);
            routerSession.AddComponent<PingComponent>();
            routerSession.AddComponent<RouterCheckComponent>();
            
            return routerSession;
        }
        
        public static async ETTask<(uint, IPEndPoint)> GetRouterAddress(this NetComponent netComponent, IPEndPoint address, uint localConn, uint remoteConn)
        {
            EntityRef<NetComponent> netComponentRef = netComponent;
            Log.Info($"start get router address: {netComponent.Root().Id} {address} {localConn} {remoteConn}");
            //return (RandomHelper.RandUInt32(), address);
            RouterAddressComponent routerAddressComponent = netComponent.Root().GetComponent<RouterAddressComponent>();
            EntityRef<RouterAddressComponent> addressesRef = routerAddressComponent;
            for (int pass = 0; pass < 2; ++pass)
            {
                int count = Math.Min(routerAddressComponent.Routers.Count, RouterAddressComponent.MaxRoutesPerPass);
                for (int i = 0; i < count; ++i)
                {
                    netComponent = netComponentRef;
                    routerAddressComponent = addressesRef;
                    if (netComponent == null || routerAddressComponent == null) return (0, null);
                    IPEndPoint candidate = routerAddressComponent.GetAddress();
                    if (candidate == null) break;
                    uint connected = await netComponent.Connect(candidate, address, localConn, remoteConn);
                    if (connected != 0) return (connected, candidate);
                }
                routerAddressComponent = addressesRef;
                if (pass == 0 && routerAddressComponent != null)
                {
                    await routerAddressComponent.RefreshAddresses();
                    routerAddressComponent = addressesRef;
                }
                if (routerAddressComponent == null) break;
            }
            return (0, null);
        }

        // 向router申请
        private static async ETTask<uint> Connect(this NetComponent netComponent, IPEndPoint routerAddress, IPEndPoint realAddress, uint localConn, uint remoteConn)
        {
            uint synFlag = remoteConn == 0? KcpProtocalType.RouterSYN : KcpProtocalType.RouterReconnectSYN;

            // 注意，session也以localConn作为id，所以这里不能用localConn作为id
            long id = (long)(((ulong)localConn << 32) | remoteConn);
            using EntityRef<RouterConnector> routerConnectorRef = netComponent.AddChildWithId<RouterConnector>(id);
            RouterConnector routerConnector = routerConnectorRef;
            int count = 20;
            byte[] sendCache = new byte[512];

            uint connectId = RandomGenerator.RandUInt32();
            sendCache.WriteTo(0, synFlag);
            sendCache.WriteTo(1, localConn);
            sendCache.WriteTo(5, remoteConn);
            sendCache.WriteTo(9, connectId);
            byte[] addressBytes = realAddress.ToString().ToByteArray();
            Array.Copy(addressBytes, 0, sendCache, 13, addressBytes.Length);
            TimerComponent timerComponent = netComponent.Root().TimerComponent;
            EntityRef<TimerComponent> timerComponentRef = timerComponent;
            Log.Info($"router connect: {localConn} {remoteConn} {routerAddress} {realAddress}");

            long lastSendTimer = 0;

            while (true)
            {
                timerComponent = timerComponentRef;
                if (timerComponent == null)
                {
                    return 0;
                }

                long timeNow = timerComponent.GetSingleton<TimeInfo>().ClientNow();
                if (timeNow - lastSendTimer > 300)
                {
                    if (--count < 0)
                    {
                        Log.Error($"router connect timeout fail! {localConn} {remoteConn} {routerAddress} {realAddress}");
                        return 0;
                    }

                    lastSendTimer = timeNow;

                    routerConnector = routerConnectorRef;
                    // 发送
                    routerConnector.Connect(sendCache, 0, addressBytes.Length + 13, routerAddress);
                }

                await timerComponent.WaitFrameAsync();

                routerConnector = routerConnectorRef;
                if (routerConnector == null) return 0;
                if (routerConnector.Flag == 0)
                {
                    continue;
                }

                return localConn;
            }
        }
    }
}
