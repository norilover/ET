using System;
using System.Net;
using System.Net.Sockets;

namespace ET.Client
{
    [EntitySystemOf(typeof(RouterAddressComponent))]
    public static partial class RouterAddressComponentSystem
    {
        [EntitySystem]
        private static void Awake(this RouterAddressComponent self, string address)
        {
            self.Address = address;
            self.DirectoryEndpoints.Clear();
            self.DirectoryIndex = 0;
            self.AddressFamily = AddressFamily.Unspecified;
            foreach (string segment in address.Split(','))
            {
                string endpoint = segment.Trim();
                if (endpoint.Length == 0) throw new ArgumentException("Empty RouterManager endpoint.");
                string url = endpoint.Contains("://") ? endpoint : $"http://{endpoint}";
                if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri) || (uri.Scheme != "http" && uri.Scheme != "https") ||
                        uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0)
                    throw new ArgumentException($"Invalid RouterManager endpoint: {endpoint}");
                self.DirectoryEndpoints.Add(uri.GetLeftPart(UriPartial.Authority));
            }
        }

        public static async ETTask Init(this RouterAddressComponent self)
        {
            EntityRef<RouterAddressComponent> selfRef = self;
            await self.RefreshAddresses();
            self = selfRef;
            self?.RefreshPeriodically().Coroutine();
        }

        public static async ETTask RefreshAddresses(this RouterAddressComponent self)
        {
            EntityRef<RouterAddressComponent> selfRef = self;
            int count = self.DirectoryEndpoints.Count;
            int first = self.DirectoryIndex;
            Exception failure = null;
            for (int offset = 0; offset < count; ++offset)
            {
                self = selfRef;
                if (self == null) return;
                int index = (first + offset) % count;
                string endpoint = self.DirectoryEndpoints[index];
                try
                {
                    string result = await HttpClientHelper.Get($"{endpoint}/get_router?v={RandomGenerator.RandUInt32()}",
                            RouterAddressComponent.DirectoryTimeoutSeconds);
                    self = selfRef;
                    if (self == null) return;
                    self.ApplyDirectory(MongoHelper.FromJson<HttpGetRouterResponse>(result), endpoint);
                    self.DirectoryIndex = index;
                    return;
                }
                catch (Exception e)
                {
                    failure = e;
                }
            }
            throw new InvalidOperationException("No RouterManager returned a valid directory.", failure);
        }

        private static void ApplyDirectory(this RouterAddressComponent self, HttpGetRouterResponse addresses, string endpoint)
        {

            // 校验完整响应后再替换，异常时继续使用上次可用的地址。
            bool useIPv6 = new Uri(endpoint).HostNameType == UriHostNameType.IPv6;
            foreach (string address in addresses.Routers)
            {
                if (NetworkHelper.ToIPEndPoint(address).AddressFamily == AddressFamily.InterNetworkV6) useIPv6 = true;
            }
            foreach (string address in addresses.Realms)
            {
                NetworkHelper.ToIPEndPoint(address);
            }
            if (self.AddressFamily == AddressFamily.Unspecified)
                self.AddressFamily = useIPv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;
            self.Routers.Clear();
            self.Routers.AddRange(addresses.Routers);
            self.Realms.Clear();
            self.Realms.AddRange(addresses.Realms);
            RandomGenerator.BreakRank(self.Routers);
            self.RouterIndex = 0;
        }

        private static async ETTask RefreshPeriodically(this RouterAddressComponent self)
        {
            EntityRef<RouterAddressComponent> selfRef = self;
            while (self != null)
            {
                await self.Root().TimerComponent.WaitAsync(RouterAddressComponent.RefreshIntervalMs);
                self = selfRef;
                if (self == null)
                {
                    return;
                }
                try
                {
                    await self.RefreshAddresses();
                }
                catch (Exception ex)
                {
                    Log.Warning($"router address refresh failed: {ex.Message}");
                }
                self = selfRef;
            }
        }

        public static IPEndPoint GetAddress(this RouterAddressComponent self)
        {
            if (self.Routers.Count == 0)
            {
                return null;
            }
            IPEndPoint address = NetworkHelper.ToIPEndPoint(self.Routers[self.RouterIndex]);
            self.RouterIndex = (self.RouterIndex + 1) % self.Routers.Count;
            if (self.AddressFamily == AddressFamily.InterNetworkV6)
            {
                return new IPEndPoint(address.Address.MapToIPv6(), address.Port);
            }
            return address;
        }

        public static IPEndPoint GetRealmAddress(this RouterAddressComponent self, string account)
        {
            if (self.Realms.Count == 0)
            {
                throw new RpcException(ErrorCode.ERR_GateLoginUnavailable, "no realm is available");
            }
            return NetworkHelper.ToIPEndPoint(self.Realms[account.Mode(self.Realms.Count)]);
        }
    }
}
