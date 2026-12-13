using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class Sticker : DiscordObject
    {
        public bool? available;
        public string description;
        public StickerFormatTypes format_type;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id = 0;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id = 0;

        public string name;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? pack_id = 0;

        public int? sort_value;
        public string tags;
        public StickerTypes type;
        public User user;
    }
}