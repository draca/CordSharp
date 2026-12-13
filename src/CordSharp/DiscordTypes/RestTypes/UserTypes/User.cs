using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class User : DiscordObject
    {
        public string avatar;
        public bool? bot;
        public string global_name;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public string username;

        public User(ulong id, string username)
        {
            this.id = id;
            this.username = username;
        }

        [JsonIgnore] public bool IsBot => bot ?? false;

        [JsonIgnore] public ulong Id => id;
    }
}