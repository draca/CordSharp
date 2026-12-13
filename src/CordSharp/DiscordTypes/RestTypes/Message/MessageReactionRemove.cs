using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class MessageReactionRemove
    {
        public bool burst;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong channel_id;

        public Emoji emoji;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong message_id;

        public ReactionTypes type;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong user_id;
    }
}