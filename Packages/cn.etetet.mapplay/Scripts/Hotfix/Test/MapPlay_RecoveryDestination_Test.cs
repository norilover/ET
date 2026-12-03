using System;
using System.Collections.Generic;
using ET.Server;

namespace ET.Test
{
    public class MapPlay_RecoveryDestination_Test : ATestHandler
    {
        public override async ETTask<int> Handle(TestContext context)
        {
            MapConfigCategory maps = new(new Dictionary<int, MapConfig>
            {
                [1] = new MapConfig(1, "Town", "Town", CopyType.Line, 1, 1, 1, "Town"),
                [2] = new MapConfig(2, "Village", "Village", CopyType.Normal, 1, 1, 1, "Village"),
                [3] = new MapConfig(3, "Dungeon", "Dungeon", CopyType.Copy, 1, 1, 1, "Dungeon"),
                [4] = new MapConfig(4, "Transport", "Transport", CopyType.Normal, 1, 1, 1, "")
            });
            await ETTask.CompletedTask;
            if (PlayerRecoveryHelper.SelectSafeMap(maps, "Village", "Town") != "Village") return 1;
            if (PlayerRecoveryHelper.SelectSafeMap(maps, "Missing", "Town") != "Town") return 2;
            if (PlayerRecoveryHelper.SelectSafeMap(maps, "Dungeon", "Town") != "Town") return 3;
            if (PlayerRecoveryHelper.SelectSafeMap(maps, "Transport", "Town") != "Town") return 5;
            try
            {
                PlayerRecoveryHelper.SelectSafeMap(maps, null, "Dungeon");
                return 4;
            }
            catch (InvalidOperationException)
            {
                return ErrorCode.ERR_Success;
            }
        }
    }
}