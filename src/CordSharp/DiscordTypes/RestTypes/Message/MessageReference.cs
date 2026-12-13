using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class MessageReference : DiscordObject
    {
        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? channel_id;

        public bool? fail_if_not_exists = true;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? message_id;

        /// <summary><see cref="Default" /> for a reply, <see cref="Forward" /> to forward the message</summary>
        public int type;

        public const int Default = 0;
        public const int Forward = 1;

        public MessageReference(ulong? message_id = null, ulong? guild_id = null, ulong? channel_id = null,
            bool? fail_if_not_exists = null)
        {
            type = 0;
            this.message_id = message_id;
            this.guild_id = guild_id;
            this.channel_id = channel_id;
            this.fail_if_not_exists = fail_if_not_exists;
        }
    }
}