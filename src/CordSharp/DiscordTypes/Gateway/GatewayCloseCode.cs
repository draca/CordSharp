namespace CordSharp.DiscordTypes.Gateway
{
    /// <summary>Close codes Discord uses on the gateway websocket</summary>
    public enum GatewayCloseCode
    {
        UnknownError = 4000,
        UnknownOpcode = 4001,
        DecodeError = 4002,
        NotAuthenticated = 4003,

        /// <summary>Bad token, fatal</summary>
        AuthenticationFailed = 4004,

        AlreadyAuthenticated = 4005,

        /// <summary>Resume with a bad sequence, identify again</summary>
        InvalidSeq = 4007,

        RateLimited = 4008,

        /// <summary>The session timed out, identify again</summary>
        SessionTimedOut = 4009,

        InvalidShard = 4010,
        ShardingRequired = 4011,
        InvalidApiVersion = 4012,
        InvalidIntents = 4013,

        /// <summary>A privileged intent that isn't enabled in the developer portal</summary>
        DisallowedIntents = 4014
    }

    public static class GatewayCloseCodes
    {
        /// <summary>Codes after which reconnecting can never succeed</summary>
        public static bool IsFatal(int code)
        {
            return code == (int)GatewayCloseCode.AuthenticationFailed ||
                   (code >= (int)GatewayCloseCode.InvalidShard && code <= (int)GatewayCloseCode.DisallowedIntents);
        }

        /// <summary>Codes after which the session is gone and the client must identify again</summary>
        public static bool RequiresNewSession(int code)
        {
            return code == (int)GatewayCloseCode.InvalidSeq || code == (int)GatewayCloseCode.SessionTimedOut;
        }
    }
}
