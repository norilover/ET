using System;

namespace ET.Server
{
    public readonly struct GateAdmissionRequest : IDisposable
    {
        private readonly EntityRef<GateSessionKeyComponent> tickets;

        private readonly bool reservation;

        public GateAdmissionRequest(GateSessionKeyComponent tickets, bool reservation)
        {
            this.tickets = tickets;
            this.reservation = reservation;
            ++tickets.PendingRequests;
            if (reservation) ++tickets.PendingReservations;
        }

        public void Dispose()
        {
            GateSessionKeyComponent owner = this.tickets;
            if (owner == null) return;
            --owner.PendingRequests;
            if (this.reservation) --owner.PendingReservations;
        }
    }
}
