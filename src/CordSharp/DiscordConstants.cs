namespace CordSharp
{
    public static class DiscordConstants
    {
        public const int discordItemsmax = 24;
        public const int oldMessage = 14; //Days
        public const string TokenEndpoint = "https://discord.com/api/oauth2/token";
        public const string AuthorizationEndpoint = "https://discord.com/oauth2/authorize";
        public const string RevocationEndpoint = "https://discord.com/api/oauth2/token/revoke";
        public const string ApiUri = "https://discord.com/api/v10";
        public const int GateWayMaxPacketSize = 4096;
        public const int MaxMessageLength = 2000;
        public const int ApiVersion = 10;
        public const int VoiceApiVersion = 9;

        /// <summary>Discord requires bots to send "DiscordBot ($url, $version)": the library's url and version</summary>
        public static readonly string UserAgent =
            $"DiscordBot (https://github.com/draca/CordSharp, {typeof(DiscordConstants).Assembly.GetName().Version?.ToString(3)})";
    }
}