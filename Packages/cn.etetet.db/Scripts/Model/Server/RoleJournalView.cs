using MongoDB.Bson;

namespace ET.Server
{
    /// <summary>单次数据库操作取得的完整已提交状态。State 是此次读取独有的内存副本。</summary>
    [EnableClass]
    public sealed class RoleJournalView
    {
        public long Epoch;
        public long Version;
        public BsonDocument State;

        // Version 即这条回执的版本；初始状态 Version = 0，无回执。
        public long LastOperationEpoch;
        public string LastOperationId;
        public string LastIntent;
    }
}
