using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class ActionRow : MessageComponent
    {
        [JsonConverter(typeof(ComponentConverter))]
        public List<MessageComponent> components = new();

        public ActionRow(List<MessageComponent>? components = null) : base(null, ComponentTypes.ActionRow)
        {
            if (components == null)
            {
                components = new List<MessageComponent>();
            }

            this.components = components;
        }
    }
}