using System.Collections.Generic;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.DiscordTypes.Gateway
{
    public class Ready
    {
        public object application;
        public List<GuildCreate> guilds;
        public string resume_gateway_url;
        public string session_id;
        public int[] shard;
        public User user;
        public int v;
    }
}