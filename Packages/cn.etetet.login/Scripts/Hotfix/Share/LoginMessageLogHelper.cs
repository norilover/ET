using System;

namespace ET
{
    public static class LoginMessageLogHelper
    {
        public static void IgnoreSensitiveMessages(Type internalTicketResponse = null)
        {
            LogMsg.Instance.AddIgnore(typeof(Main2NetClient_Login));
            LogMsg.Instance.AddIgnore(typeof(C2R_Login));
            LogMsg.Instance.AddIgnore(typeof(R2C_Login));
            LogMsg.Instance.AddIgnore(typeof(C2G_LoginGate));
            if (internalTicketResponse != null) LogMsg.Instance.AddIgnore(internalTicketResponse);
        }
    }
}