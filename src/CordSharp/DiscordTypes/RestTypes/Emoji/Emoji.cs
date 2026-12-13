using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class Emoji : DiscordObject
    {
        public bool? animated;
        public bool? available;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public bool? managed;
        public string name;
        public bool? require_colons;

        [JsonConverter(typeof(SnowflakeListConverter))]
        public List<ulong> roles;

        public User user;

        public Emoji(ulong id, string name)
        {
            this.id = id;
            this.name = name;
        }


        public override string ToString()
        {
            return $"<:{name}:{id}>";
        }

        public string ToUrlEncode()
        {
            // Unicode emoji go by the emoji itself, custom ones by name:id
            return Uri.EscapeDataString(id == 0 ? name : $"{name}:{id}");
        }
    }
}