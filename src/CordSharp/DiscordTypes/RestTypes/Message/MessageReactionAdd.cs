using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class MessageReactionAdd
    {
        public bool burst;
        public List<string> burst_colors;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong channel_id;

        public Emoji emoji;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        public GuildMember member;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? message_author_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong message_id;

        public ReactionTypes type;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong user_id;

        public MessageReactionAdd(ulong user_id, ulong channel_id, ulong message_id, GuildMember? member,
            ulong? guild_id, Emoji emoji, bool burst, ReactionTypes type, ulong message_author_id,
            List<string>? burst_colors)
        {
            this.user_id = user_id;
            this.channel_id = channel_id;
            this.message_id = message_id;
            this.member = member;
            this.guild_id = guild_id;
            this.emoji = emoji;
            this.burst = burst;
            this.type = type;
            this.message_author_id = message_author_id;
            this.burst_colors = burst_colors;
        }
    }
}