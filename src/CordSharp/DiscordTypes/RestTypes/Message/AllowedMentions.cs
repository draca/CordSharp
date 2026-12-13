using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    /// <summary>
    ///     Which mentions in an outgoing message actually ping. Without it Discord pings everything the text contains,
    ///     including @everyone and @here.
    /// </summary>
    public class AllowedMentions
    {
        public const string Users = "users";
        public const string Roles = "roles";
        public const string Everyone = "everyone";

        /// <summary>Mention types to ping: "users", "roles", "everyone". Empty pings nothing.</summary>
        public List<string> parse;

        /// <summary>For replies, whether to ping the author of the message replied to</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? replied_user;

        [JsonConverter(typeof(SnowflakeListConverter))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ulong> roles;

        [JsonConverter(typeof(SnowflakeListConverter))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ulong> users;

        public AllowedMentions(List<string>? parse = null, List<ulong>? users = null, List<ulong>? roles = null,
            bool? replied_user = null)
        {
            this.parse = parse ?? new List<string>();
            this.users = users;
            this.roles = roles;
            this.replied_user = replied_user;
        }

        /// <summary>Pings users and roles, and the author of a replied message, but never @everyone/@here.</summary>
        public static AllowedMentions NoEveryone => new(new List<string> { Users, Roles }, replied_user: true);

        /// <summary>Pings nobody</summary>
        public static AllowedMentions None => new(new List<string>(), replied_user: false);

        /// <summary>Pings everything in the text, the same as sending no allowed_mentions</summary>
        public static AllowedMentions All => new(new List<string> { Users, Roles, Everyone }, replied_user: true);
    }
}
