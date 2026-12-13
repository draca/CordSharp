using System.Collections.Generic;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.Builders
{
    public class ActionRowBuilder
    {
        private readonly List<MessageComponent> components = new();

        public ActionRow Build()
        {
            ActionRow actionRow = new(components);

            return actionRow;
        }

        public ActionRowBuilder WithButton(string label, string value)
        {
            Button button = new(value, 1, label);
            components.Add(button);

            return this;
        }
    }
}