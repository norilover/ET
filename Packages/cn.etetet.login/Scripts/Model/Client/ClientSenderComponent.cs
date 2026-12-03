namespace ET.Client
{
    [ComponentOf(typeof(Scene))]
    public class ClientSenderComponent: Entity, IAwake, IDestroy
    {
        public long fiberId;

        public FiberInstanceId FiberInstanceId;
        public string LoginAddress;
        public string LoginAccount;
        [MongoDB.Bson.Serialization.Attributes.BsonIgnore]
        public string LoginPassword;
        public bool Recovering;
        public bool ConnectionLost;
        public bool EnterRequested;
        public bool MapSnapshotApplied;
        public const int RecoveryAttempts = 12;
        public const int RecoveryRetryMs = 2000;
        public const int SnapshotTimeoutMs = 30000;
    }
}
