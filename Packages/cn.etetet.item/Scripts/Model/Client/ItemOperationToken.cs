namespace ET.Client
{
    public readonly struct ItemOperationToken
    {
        public readonly long ExpectedVersion;
        public readonly string OperationId;

        public ItemOperationToken(long expectedVersion, string operationId)
        {
            this.ExpectedVersion = expectedVersion;
            this.OperationId = operationId;
        }
    }
}
