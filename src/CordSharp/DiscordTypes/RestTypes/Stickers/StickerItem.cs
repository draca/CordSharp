using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class StickerItem
    {
        public StickerFormatTypes format_type;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public string name;

        public StickerItem(ulong id, string name, StickerFormatTypes format_type)
        {
            this.id = id;
            this.name = name;
            this.format_type = format_type;
        }
    }
}