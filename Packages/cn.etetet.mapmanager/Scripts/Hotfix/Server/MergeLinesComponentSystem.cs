using System;
using System.Collections.Generic;
using System.Linq;

namespace ET.Server
{
    [EntitySystemOf(typeof(MergeLinesComponent))]
    public static partial class MergeLinesComponentSystem
    {
        [EntitySystem]
        private static void Awake(this MergeLinesComponent self)
        {
            self.StartCheckAsync().Coroutine();
            self.StartTransferAsync().Coroutine();
        }
        
        [EntitySystem]
        private static void Destroy(this MergeLinesComponent self)
        {
        }
        
        private static async ETTask StartTransferAsync(this MergeLinesComponent self)
        {
            EntityRef<MergeLinesComponent> selfRef = self;
            TimerComponent timer = self.Root().TimerComponent;
            while (true)
            {
                await timer.WaitAsync(100);
                self = selfRef;
                if (self == null)
                {
                    return;
                }
                await self.TransferAsync();
            }
        }

        private static async ETTask TransferAsync(this MergeLinesComponent self)
        {
            MapInfo mapInfo = self.GetParent<MapInfo>();
            EntityRef<MapInfo> mapInfoRef = mapInfo;
            EntityRef<MergeLinesComponent> selfRef = self;
            // 如果有合线
            while (self.WaitMergetQueue.Count > 0)
            {
                MergeLineInfo mergeLineInfo = self.WaitMergetQueue.Peek();
                if (self.GetSingleton<TimeInfo>().ServerNow() - mergeLineInfo.Time > 1)
                {
                    self.WaitMergetQueue.Dequeue();
                    
                    // 合线，把mapCopy2合并到mapCopy1
                    try
                    {
                        await self.MergeLines(mergeLineInfo.LineNum1, mergeLineInfo.LineNum2);
                    }
                    catch (Exception e)
                    {
                        Log.Warning($"Map line merge interrupted: {mergeLineInfo.LineNum1}/{mergeLineInfo.LineNum2} {e.Message}");
                    }
                    finally
                    {
                        mapInfo = mapInfoRef;
                        if (mapInfo != null)
                        {
                            RestoreAfterMerge(mapInfo.GetChild<MapCopy>(mergeLineInfo.LineNum1));
                            RestoreAfterMerge(mapInfo.GetChild<MapCopy>(mergeLineInfo.LineNum2));
                        }
                    }
                    self = selfRef;
                    mapInfo = mapInfoRef;
                    if (self == null || mapInfo == null) return;

                }
                else
                {
                    break;
                }
            }
        }
        
        private static void RestoreAfterMerge(MapCopy copy)
        {
            if (copy?.Status == MapCopyStatus.WaitMerge) copy.Status = MapCopyStatus.Running;
        }

        // line2合并到line1
        public static async ETTask MergeLines(this MergeLinesComponent self, long line1, long line2)
        {
            MapInfo mapInfo = self.GetParent<MapInfo>();
            if (!mapInfo.GetParent<MapManagerComponent>().AcceptsWork()) return;
            Log.Debug($"start merge lines: {mapInfo.MapName} {line1} {line2}");
         
            EntityRef<MapInfo> mapInfoRef = mapInfo;
            MapCopy mapCopy1 = mapInfo.GetChild<MapCopy>(line1);
            MapCopy mapCopy2 = mapInfo.GetChild<MapCopy>(line2);
            EntityRef<MapCopy> mapCopy1Ref = mapCopy1;
            EntityRef<MapCopy> mapCopy2Ref = mapCopy2;
            EntityRef<MergeLinesComponent> mergeRef = self;

            if (mapCopy1.Status != MapCopyStatus.WaitMerge || mapCopy2.Status != MapCopyStatus.WaitMerge)
            {
                throw new Exception($"map copy not running: {mapInfo.MapName} {line1} {line2}");
            }
            
            MessageLocationSenderComponent messageLocationSender = self.Root().GetComponent<MessageLocationSenderComponent>();
            MessageLocationSenderOneType messageLocationSenderOneType = messageLocationSender.Get(LocationType.Unit);
            EntityRef<MessageLocationSenderOneType> messageLocationSenderOneTypeRef = messageLocationSenderOneType;
            // 通知传送
            foreach (long playerId in mapCopy2.Players.ToArray())
            {
                MapManager2Map_NotifyPlayerTransferRequest request = MapManager2Map_NotifyPlayerTransferRequest.Create();
                mapInfo = mapInfoRef;
                mapCopy1 = mapCopy1Ref;
                if (mapInfo == null || mapCopy1 == null || !mapInfo.GetParent<MapManagerComponent>().AcceptsWork()) return;
                request.MapName = mapInfo.MapName;
                request.MapId = mapCopy1.Id;
                messageLocationSenderOneType = messageLocationSenderOneTypeRef;
                await messageLocationSenderOneType.Call(playerId, request);

                mapInfo = mapInfoRef;
                if (mapInfo == null) return;
                Log.Debug($"merge lines transfer: {mapInfo.MapName} transfer {playerId} to line {line1}");
            }

            self = mergeRef;
            mapCopy1 = mapCopy1Ref;
            mapCopy2 = mapCopy2Ref;
            if (self == null || mapCopy1 == null || mapCopy2 == null) return;
            // 合并等待玩家
            if (mapCopy2.Players.Count > 0)
            {
                mapCopy1.Status = MapCopyStatus.Running;
                mapCopy2.Status = MapCopyStatus.Running;
                Log.Warning($"Map merge still has players: {mapCopy2.Id}");
                return;
            }

            // 设置状态
            mapCopy1.Status = MapCopyStatus.Running;
            mapCopy1.MergeTime = self.GetSingleton<TimeInfo>().ServerNow();

            // Transfers release the map-name lock while delivering RPCs. Recheck the
            // roster under that lock before closing the source line.
            using var guard = await self.Root().CoroutineLockComponent.Wait(CoroutineLockType.MapPlacement, mapInfo.MapName.GetLongHashCode());
            mapCopy2 = mapCopy2Ref;
            if (mapCopy2 == null || mapCopy2.Status != MapCopyStatus.WaitMerge) return;
            mapCopy2.Status = MapCopyStatus.Running;
            await MapRosterRecovery.RetireEmpty(mapCopy2, true);
        }
        

        private static async ETTask StartCheckAsync(this MergeLinesComponent self)
        {
            EntityRef<MergeLinesComponent> selfRef = self;
            TimerComponent timer = self.Root().TimerComponent;
            while (true)
            {
                await timer.WaitAsync(1000);
                self = selfRef;
                if (self == null)
                {
                    return;
                }
                self.CheckAsync();
            }
        }

        private static void CheckAsync(this MergeLinesComponent self)
        {
            MapInfo mapInfo = self.GetParent<MapInfo>();

            if (!mapInfo.GetParent<MapManagerComponent>().AcceptsWork()) return;
            MapConfig mapConfig = self.Fiber().GetSingleton<MapConfigCategory>().GetByName(mapInfo.MapName);
            
            foreach ((long line1, Entity e1) in mapInfo.Children)
            {
                MapCopy mapCopy1 = e1 as MapCopy;
                if (!MapPlacementHelper.IsAvailable(mapCopy1, false) || mapCopy1.Restored || mapCopy1.MapActor == default || mapCopy1.Status != MapCopyStatus.Running)
                {
                    continue;
                }
                if (mapCopy1.WaitEnterPlayer.Count > 0)
                {
                    // 有等待进入的玩家，不能合线
                    continue;
                }

                if (mapCopy1.Players.Count == 0)
                {
                    continue;
                }
                foreach ((long line2, Entity e2) in mapInfo.Children)
                {
                    if (line2 <= line1)
                    {
                        continue;
                    }
                    MapCopy mapCopy2 = e2 as MapCopy;
                    if (mapCopy2.Restored || mapCopy2.MapActor == default || mapCopy2.Status != MapCopyStatus.Running)
                    {
                        continue;
                    }
                    if (mapCopy2.WaitEnterPlayer.Count > 0)
                    {
                        // 有等待进入的玩家，不能合线
                        continue;
                    }
                    
                    if (mapCopy2.Players.Count == 0)
                    {
                        continue;
                    }
                    
                    // 记录下来，可以合线
                    if (mapCopy1.Players.Count + mapCopy2.Players.Count <= mapConfig.RecommendPlayerNum)
                    {
                        mapCopy1.Status = MapCopyStatus.WaitMerge;
                        mapCopy2.Status = MapCopyStatus.WaitMerge;
                        self.WaitMergetQueue.Enqueue(new MergeLineInfo() {LineNum1 = line1, LineNum2 = line2, Time = self.GetSingleton<TimeInfo>().ServerNow()});
                        // 通知两个场景的玩家，1分钟后合线
                        Log.Info($"map can merge lines, {mapInfo.MapName} line1: {line1} {mapCopy1.Players.Count}, line2: {line2} {mapCopy2.Players.Count}");
                        break;
                    }
                }
            }
        }
    }
}
