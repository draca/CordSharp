using System.Collections.Generic;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class ModalSubmit : InteractionCallbackData
    {
        public string custom_id;
        public string title;

        public ModalSubmit(string title, string custom_id, List<MessageComponent> components)
        {
            this.title = title;
            this.custom_id = custom_id;
            this.components = components;
        }
    }
}