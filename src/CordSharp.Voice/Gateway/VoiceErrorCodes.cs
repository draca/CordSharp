using System.Collections.Generic;
using System.Net.WebSockets;

namespace CordSharp.Voice.Gateway
{
    internal class VoiceErrorCodes
    {
        public static bool NeedReset(WebSocketCloseStatus value)
        {
            List<int> closecodes = new() { 0, 4009, 4006, 4014, 4022 };

            if (closecodes.Contains((int)value))
            {
                return true;
            }

            return false;
        }
    }
}