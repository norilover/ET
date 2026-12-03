namespace ET.Server
{
    public static class UnitGateBinding
    {
        public static bool CanBind(ActorId currentGate, long currentEpoch, ActorId nextGate, long nextEpoch)
        {
            return nextGate != default && nextEpoch > 0 &&
                    (nextEpoch > currentEpoch || (nextEpoch == currentEpoch && currentGate == nextGate));
        }
    }
}
