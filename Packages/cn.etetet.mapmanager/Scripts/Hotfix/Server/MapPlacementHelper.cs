using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace ET.Server
{
    public static class MapPlacementHelper
    {
        public static ServiceInfo SelectHost(MapManagerComponent manager, CopyType type)
        {
            List<ServiceInfo> hosts = manager.Root().GetComponent<ServiceDiscoveryProxy>()
                    .GetBySceneTypeAndZone(SceneType.MapHost, manager.Zone());
            var used = new Dictionary<string, int>();
            foreach (var mapRef in manager.MapInfos.Values)
            {
                MapInfo info = mapRef;
                foreach (Entity entity in info.Children.Values)
                {
                    MapCopy copy = (MapCopy)entity;
                    if (copy.HostBoot == null) continue;
                    used.TryGetValue(copy.HostBoot, out int count);
                    used[copy.HostBoot] = count + 1;
                }
            }

            ServiceInfo best = null;
            int bestFree = 0;
            foreach (ServiceInfo host in hosts)
            {
                if (!host.Metadata.TryGetValue(MapHostComponent.BootMetadata, out string boot) ||
                    !host.Metadata.TryGetValue(MapHostComponent.SlotsMetadata, out string capacity) ||
                    !int.TryParse(capacity, out int slots)) continue;
                if (manager.LastRefusedHost == boot && Stopwatch.GetTimestamp() < manager.HostRetryAfter) continue;
                if (!host.Metadata.TryGetValue(MapHostComponent.TypesMetadata, out string types) || !MapHostAdmission.Supports(types, type)) continue;
                used.TryGetValue(boot, out int count);
                if (host.Metadata.TryGetValue(MapHostComponent.UsedMetadata, out string seen) && int.TryParse(seen, out int observed))
                    count = Math.Max(count, observed);
                int free = slots - count;
                if (free <= 0) continue;
                if (free > bestFree || (free == bestFree && string.CompareOrdinal(host.SceneName, best.SceneName) < 0))
                {
                    best = host;
                    bestFree = free;
                }
            }
            return best;
        }

        public static bool IsAvailable(MapCopy copy, bool allowDraining = true)
        {
            if (copy.CreationId == 0) return true;
            foreach (ServiceInfo host in copy.Root().GetComponent<ServiceDiscoveryProxy>().GetBySceneTypeAndZone(SceneType.MapHost, copy.Zone()))
            {
                if (host.ActorId == copy.HostActor && host.Metadata.TryGetValue(MapHostComponent.BootMetadata, out string boot) && boot == copy.HostBoot)
                    return allowDraining || (host.Metadata.TryGetValue(MapHostComponent.SlotsMetadata, out string limit) && int.TryParse(limit, out int slots) && slots > 0);
            }
            return false;
        }

        public static bool IsHostDraining(MapCopy copy)
        {
            return IsAvailable(copy) && !IsAvailable(copy, false);
        }

        public static async ETTask<MapCopy> Prepare(MapCopy copy, long allocation, long player, bool previousGrant)
        {
            MapInfo info = copy.GetParent<MapInfo>();
            EntityRef<MapCopy> copyRef = copy;
            EntityRef<MapInfo> infoRef = info;
            string name = info.MapName;
            long id = copy.Id;
            ActorId actor = copy.MapActor;
            long leaseId;
            bool accepting, retired;
            if (actor == default && copy.CreationId != 0)
            {
                MapHost_CreateRequest create = MapHost_CreateRequest.Create();
                create.MapName = name;
                create.MapId = id;
                create.CreationId = copy.CreationId;
                create.HostBoot = copy.HostBoot;
                MapHost_CreateResponse response = (MapHost_CreateResponse)await copy.Root().GetComponent<MessageSender>().Call(copy.HostActor, create, false);
                if (response.Error != ErrorCode.ERR_Success)
                {
                    // A definitive refusal means there is no Fiber belonging to this
                    // placement on that host. Unknown outcomes retain the reservation.
                    if (response.Error == ErrorCode.ERR_MapHostRefusedCreation)
                    {
                        copy = copyRef;
                        MapManagerComponent manager = copy.Root().GetComponent<MapManagerComponent>();
                        manager.LastRefusedHost = copy.HostBoot;
                        manager.HostRetryAfter = Stopwatch.GetTimestamp() + 2 * Stopwatch.Frequency * MapHostComponent.AdvertiseIntervalMs / 1000;
                        await MapPlacementStore.MarkClosing(copy.Root(), name, id, copy.CreationId);
                        copy = copyRef;
                        await MapPlacementStore.Forget(copy.Root(), name, id, copy.CreationId);
                        info = infoRef;
                        info.RemoveChild(id);
                        throw new RpcException(ErrorCode.ERR_Cancel, "Map host refused creation; retry the same allocation.");
                    }
                    throw new RpcException(response.Error, "Map host could not create map.");
                }
                copy = copyRef;
                actor = response.MapActorId;
                if (actor == default || actor.Address != copy.HostActor.Address)
                    throw new InvalidOperationException("Invalid map host response.");
                leaseId = response.LeaseId;
                accepting = response.Accepting;
                retired = response.Retired;
                if (previousGrant && !accepting && !retired)
                {
                    var probe = (Map_QueryAdmissionResponse)await copy.Root().GetComponent<MessageSender>().Call(actor, Map_QueryAdmission.Create());
                    accepting = probe.Accepting && probe.LeaseId == leaseId;
                    retired = probe.Retired;
                }
            }
            else
            {
                if (actor == default)
                {
                    if (copy.FiberId == 0)
                    {
                        long fiberId = await info.Fiber().CreateFiber(SchedulerType.ThreadPool, id, SceneType.Map, $"{name}@{id}");
                        copy = copyRef;
                        copy.FiberId = fiberId;
                    }
                    actor = new ActorId(copy.GetSingleton<AddressSingleton>().InnerAddress, new FiberInstanceId(copy.FiberId));
                }
                var probe = (Map_QueryAdmissionResponse)await copy.Root().GetComponent<MessageSender>().Call(actor, Map_QueryAdmission.Create());
                if (probe.HostDraining && !previousGrant)
                {
                    copy = copyRef;
                    await MapPlacementStore.ReleaseUngrant(copy, allocation, player);
                    throw new RpcException(ErrorCode.ERR_Cancel, "Map host is draining.");
                }
                leaseId = probe.LeaseId;
                accepting = probe.Accepting;
                retired = probe.Retired;
            }

            copy = copyRef;
            if (copy.MapLease != 0 && copy.MapLease != leaseId)
                throw new RpcException(ErrorCode.ERR_Cancel, "Map incarnation changed before admission.");
            copy.MapLease = leaseId;
            if (retired)
            {
                await MapPlacementRetirement.Retire(copy);
                return null;
            }
            if (copy.CreationId != 0)
            {
                if (leaseId == 0) throw new RpcException(ErrorCode.ERR_Cancel, "Map has no verified lease.");
                accepting = await MapPlacementStore.MarkReady(copy.Root(), name, id, copy.CreationId,
                        actor.FiberInstanceId.Fiber, leaseId, accepting, allocation, player);
                copy = copyRef;
            }
            if (!accepting)
            {
                if (await MapPlacementRetirement.RetireIfExpired(copy)) return null;
                throw new RpcException(ErrorCode.ERR_Cancel, "Map lease cannot currently accept players.");
            }
            copy.FiberId = actor.FiberInstanceId.Fiber;
            copy.MapActor = actor;
            return copy;
        }
    }
}