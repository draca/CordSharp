using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class InteractionData : DiscordObject
    {
        public ComponentTypes? component_type;

        [JsonConverter(typeof(ComponentConverter))]
        public List<MessageComponent>? components;

        public string? custom_id;
        public List<Embed>? embeds;

        /// <summary>Attachments, users, roles, channels etc. referenced by the options (ids are the keys)</summary>
        public InteractionResolvedData? resolved;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? target_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? id;

        public string? name;
        public List<ApplicationCommandOption>? options;
        public ApplicationCommandTypes? type;
        public List<string>? values;


        /// <summary>
        ///     Every leaf component of a modal submit or message, with action rows, labels, sections and containers
        ///     unwrapped.
        /// </summary>
        public List<MessageComponent> GetFlattenComponents()
        {
            List<MessageComponent> result = new();
            Flatten(components, result);
            return result;
        }

        private static void Flatten(IEnumerable<MessageComponent> source, List<MessageComponent> result)
        {
            if (source == null)
            {
                return;
            }

            foreach (MessageComponent component in source)
            {
                switch (component)
                {
                    case ActionRow row:
                        Flatten(row.components, result);
                        break;
                    case Container container:
                        Flatten(container.components, result);
                        break;
                    case Section section:
                        Flatten(section.components, result);
                        if (section.accessory != null)
                        {
                            result.Add(section.accessory);
                        }

                        break;
                    case Label label:
                        if (label.component != null)
                        {
                            result.Add(label.component);
                        }

                        break;
                    case null:
                        break;
                    default:
                        result.Add(component);
                        break;
                }
            }
        }
    }
}