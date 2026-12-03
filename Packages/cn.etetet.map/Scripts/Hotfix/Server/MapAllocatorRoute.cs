using System;
using System.Diagnostics;

namespace ET.Server
{
    [FriendOf(typeof(ServiceInfo))]
    public static class MapAllocatorRoute
    {
        public const string ActiveKey = "MapAllocatorActive";
        public const string EpochKey = "MapAllocatorEpoch";
        private const int ElectionWaitMs = 250;
        // Includes a complete 16s lease, a follower poll and directory restore.
        private const int ElectionWindowMs = 30000;

        public static bool IsUnconfirmed(int error) => error == ErrorCode.ERR_MessageTimeout ||
                error == ErrorCode.ERR_Timeout || error == ErrorCode.ERR_NotFoundActor;

        private static string Select(ServiceDiscoveryProxy proxy)
        {
            string selected = null;
            long epoch = -1;
            string legacy = null;
            int legacyCount = 0;
            bool managed = false;
            foreach (ServiceInfo service in proxy.GetBySceneTypeAndZone(SceneType.MapManager, proxy.Zone()))
            {
                if (!service.Metadata.TryGetValue(ActiveKey, out string active))
                {
                    legacy = service.SceneName;
                    ++legacyCount;
                    continue;
                }
                managed = true;
                if (active != "1") continue;
                long term = 0;
                if (service.Metadata.TryGetValue(EpochKey, out string text) && !long.TryParse(text, out term)) continue;
                if (term > epoch)
                {
                    selected = service.SceneName;
                    epoch = term;
                }
                else if (term == epoch && selected != service.SceneName)
                {
                    // 同任期有两个主时等目录收敛，不能随机向两个分配者创建同一副本。
                    selected = null;
                }
            }
            return managed ? selected : legacyCount == 1 ? legacy : null;
        }

        public static async ETTask NotifyCommittedMember(ServiceDiscoveryProxy proxy, IRequest notice)
        {
            try
            {
                await Call(proxy, notice);
            }
            catch (Exception error)
            {
                // Location already committed the membership. The allocator's reconciliation retries from Mongo.
                Log.Warning($"map membership notification {notice.GetType().Name} awaiting reconciliation: {error.Message}");
            }
        }
        public static async ETTask<IResponse> Call(ServiceDiscoveryProxy proxy, IRequest request)
        {
            EntityRef<ServiceDiscoveryProxy> proxyRef = proxy;
            long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * ElectionWindowMs / 1000;
            while (Stopwatch.GetTimestamp() < deadline)
            {
                string target = Select(proxy);
                if (target != null)
                {
                    try
                    {
                        IResponse result = await proxy.Call(target, request, false);
                        if (result.Error == ErrorCode.ERR_Success) return result;
                        if (result.Error != ErrorCode.ERR_Cancel && !IsUnconfirmed(result.Error))
                            throw new RpcException(result.Error, result.Message);
                    }
                    catch (RpcException e) when (IsUnconfirmed(e.Error))
                    {
                        // The old allocator may already have committed. Keep the request and its allocation id.
                    }
                }

                proxy = proxyRef;
                if (proxy == null) break;
                await proxy.Root().TimerComponent.WaitAsync(ElectionWaitMs);
                proxy = proxyRef;
                if (proxy == null) break;
            }
            throw new RpcException(ErrorCode.ERR_Timeout, "no active map allocator accepted the request");
        }
    }
}
