using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class ModifyGuildMember
    {
        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? channel_id;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public DateTime? communication_disabled_until;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? deaf;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? mute;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string nick;

        [JsonConverter(typeof(SnowflakeListConverter))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ulong> roles;

        public ModifyGuildMember(string? nick = null, List<ulong>? roles = null, bool? mute = null, bool? deaf = null,
            ulong? channel_id = null, DateTime? communication_disabled_until = null)
        {
            this.nick = nick;
            this.roles = roles;
            this.mute = mute;
            this.deaf = deaf;
            this.channel_id = channel_id;
            this.communication_disabled_until = communication_disabled_until;
        }
    }
}