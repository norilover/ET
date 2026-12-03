namespace ET.Server
{
    [ComponentOf(typeof(Unit))]
    public class MapWriterComponent : Entity, IAwake, ITransfer
    {
        public long Token;
        public long PendingMove;
        public bool Incoming;
        public bool ChangeScene;
    }
}