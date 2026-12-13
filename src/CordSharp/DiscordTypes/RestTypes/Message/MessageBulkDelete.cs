using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class MessageBulkDelete
    {
        [JsonConverter(typeof(SnowflakeListConverter))]
        public List<ulong> messages;

        public MessageBulkDelete()
        {
            messages = new List<ulong>();
        }
    }
}