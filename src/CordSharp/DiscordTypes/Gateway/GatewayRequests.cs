using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.Gateway
{
    /// <summary>Op 8: asks for members, which arrive as GUILD_MEMBERS_CHUNK events</summary>
    public class RequestGuildMembers
    {
        public string guild_id;

        /// <summary>0 means all members, only allowed with an empty query</summary>
        public int limit;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string nonce;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? presences;

        /// <summary>Username prefix, "" for all. Leave null when using user_ids.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string query;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<string> user_ids;
    }

    /// <summary>Op 31: asks for the soundboard sounds of guilds, answered with SOUNDBOARD_SOUNDS events</summary>
    public class RequestSoundboardSounds
    {
        public List<string> guild_ids;
    }
}
