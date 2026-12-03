namespace ET.Server
{
    [ComponentOf(typeof(Scene))]
    public class MapInstanceLeaseComponent : Entity, IAwake
    {
        public const int LeaseMilliseconds = 30000;
        public long LeaseId;
        public long Deadline;
    }
}