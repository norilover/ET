namespace ET
{
    public static partial class ErrorCode
    {
        public const int ERR_LoginCredentials = ErrorCode.ERR_WithException + PackageType.Login * 1000 + 3;
        public const int ERR_GateLoginUnavailable = ErrorCode.ERR_WithException + PackageType.Login * 1000 + 2;
        public const int ERR_ConnectGateKeyError = ErrorCode.ERR_WithException + PackageType.Login * 1000 + 1; // 100009001
    }
}