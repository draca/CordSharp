using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class GuildMember : DiscordObject
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public DateTime? communication_disabled_until;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        public string nick;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string permissions;

        [JsonConverter(typeof(SnowflakeListConverter))]
        public List<ulong> roles;

        public User user;

        public GuildMember(ulong? guild_id = null, User? user = null, string? nick = null, List<ulong>? roles = null,
            string? permissions = null)
        {
            this.guild_id = guild_id;
            this.user = user;
            this.nick = nick;
            this.roles = roles;
            this.permissions = permissions;
        }

        [JsonIgnore] public ulong Id => user.id;

        [JsonIgnore] public string Username => user.username;

        [JsonIgnore] public bool IsBot => user.bot ?? false;


        public bool IsAdmin()
        {
            return PremissiondUtil.hasPremission(permissions, Permissions.ADMINISTRATOR);
        }
    }
}