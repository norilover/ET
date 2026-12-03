using System;

namespace ET.Server
{
    public readonly struct MapAllocatorRequest : IDisposable
    {
        private readonly EntityRef<MapManagerComponent> owner;
        public readonly bool Accepted;

        public MapAllocatorRequest(MapManagerComponent manager)
        {
            owner = manager;
            Accepted = manager.AcceptsWork() && !manager.HandoffPending;
            if (Accepted) ++manager.Requests;
        }

        public void Dispose()
        {
            MapManagerComponent manager = owner;
            if (Accepted && manager != null) --manager.Requests;
        }
    }
}
