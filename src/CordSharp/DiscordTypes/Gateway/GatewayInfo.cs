namespace CordSharp.DiscordTypes.Gateway
{
    /// <summary>GET /gateway/bot</summary>
    internal class GatewayInfo
    {
        public SessionStartLimit session_start_limit;

        /// <summary>Recommended shard count</summary>
        public int shards = 1;

        public string url = "";
    }

    /// <summary>How many more times the bot may identify before <see cref="reset_after" /> ms pass</summary>
    public class SessionStartLimit
    {
        /// <summary>Shards that may identify at the same time (per 5 s)</summary>
        public int max_concurrency = 1;

        public int remaining;
        public int reset_after;
        public int total;
    }
}
