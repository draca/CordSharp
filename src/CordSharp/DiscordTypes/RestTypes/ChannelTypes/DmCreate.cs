using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes.ChannelTypes
{
    public class DmCreate
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong recipient_id;

        public DmCreate(ulong recipient_id)
        {
            this.recipient_id = recipient_id;
        }
    }
}