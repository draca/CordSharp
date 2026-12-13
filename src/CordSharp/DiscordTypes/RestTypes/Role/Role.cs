using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class Role : DiscordObject
    {
        public int color;
        public int flags;
        public bool hoist;
        public string icon;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong id;

        public bool managed;
        public bool mentionable;
        public string name;
        public string permissions;
        public int position;
        public string unicode_emoji;

        public Role(string name, ulong id = 0, int color = 0, bool hoist = false, string? icon = null,
            string? unicode_emoji = null, int position = 1, string permissions = "0", bool managed = false,
            bool mentionable = true, int flags = 0)
        {
            this.id = id;
            this.name = name;
            this.color = color;
            this.hoist = hoist;
            this.icon = icon;
            this.unicode_emoji = unicode_emoji;
            this.position = position;
            this.permissions = permissions;
            this.managed = managed;
            this.mentionable = mentionable;
            this.flags = flags;
        }
    }
}