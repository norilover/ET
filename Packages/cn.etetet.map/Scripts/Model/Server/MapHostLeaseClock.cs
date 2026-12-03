using System.Threading;

namespace ET.Server
{
    // The host and its child map fibers share only these monotonic lease bounds.
    public sealed class MapHostLeaseClock : Singleton<MapHostLeaseClock>, IInheritableSingleton
    {
        private long until;
        private long deadline;
        public long UntilUnixMs => Interlocked.Read(ref until);
        public long Deadline => Interlocked.Read(ref deadline);

        public void Publish(long serverUntil, long localDeadline)
        {
            Interlocked.Exchange(ref until, serverUntil);
            Interlocked.Exchange(ref deadline, localDeadline);
        }
    }
}
