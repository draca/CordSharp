using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class StickerPack
    {
        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong banner_asset_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong cover_sticker_id;

        public string description;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public string name;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong sku_id;

        public List<Sticker> stickers = new();
    }
}