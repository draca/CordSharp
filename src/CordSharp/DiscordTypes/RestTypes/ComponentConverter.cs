using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CordSharp.DiscordTypes.RestTypes
{
    /// <summary>Reads a component list into the right MessageComponent subclass for each type.</summary>
    internal class ComponentConverter : JsonConverter<List<MessageComponent>>
    {
        internal static MessageComponent Parse(JToken token)
        {
            if (token is not JObject obj)
            {
                return null;
            }

            int? type = obj["type"]?.Type == JTokenType.Integer ? obj["type"]!.Value<int>() : null;
            string json = obj.ToString(Formatting.None);

            return (ComponentTypes?)type switch
            {
                ComponentTypes.ActionRow => JsonConvert.DeserializeObject<ActionRow>(json),
                ComponentTypes.Button => JsonConvert.DeserializeObject<Button>(json),
                ComponentTypes.TextInput => JsonConvert.DeserializeObject<TextInput>(json),
                ComponentTypes.StringSelect or ComponentTypes.UserSelect or ComponentTypes.RoleSelect
                    or ComponentTypes.MentionableSelect or ComponentTypes.ChannelSelect =>
                    JsonConvert.DeserializeObject<SelectMenu>(json),
                ComponentTypes.Section => JsonConvert.DeserializeObject<Section>(json),
                ComponentTypes.TextDisplay => JsonConvert.DeserializeObject<TextDisplay>(json),
                ComponentTypes.Thumbnail => JsonConvert.DeserializeObject<Thumbnail>(json),
                ComponentTypes.MediaGallery => JsonConvert.DeserializeObject<MediaGallery>(json),
                ComponentTypes.File => JsonConvert.DeserializeObject<FileComponent>(json),
                ComponentTypes.Separator => JsonConvert.DeserializeObject<Separator>(json),
                ComponentTypes.Container => JsonConvert.DeserializeObject<Container>(json),
                ComponentTypes.Label => JsonConvert.DeserializeObject<Label>(json),
                ComponentTypes.FileUpload => JsonConvert.DeserializeObject<FileUpload>(json),
                ComponentTypes.RadioGroup => JsonConvert.DeserializeObject<RadioGroup>(json),
                ComponentTypes.CheckboxGroup => JsonConvert.DeserializeObject<CheckboxGroup>(json),
                ComponentTypes.Checkbox => JsonConvert.DeserializeObject<Checkbox>(json),
                _ => ParseUnknown(obj, type)
            };
        }

        private static MessageComponent ParseUnknown(JObject obj, int? type)
        {
            UnknownComponent unknown = new() { type = (ComponentTypes?)type };
            foreach (JProperty property in obj.Properties())
            {
                if (property.Name != "type" && property.Name != "custom_id")
                {
                    unknown.data[property.Name] = property.Value;
                }
            }

            unknown.custom_id = obj["custom_id"]?.ToString();
            return unknown;
        }

        public override List<MessageComponent> ReadJson(JsonReader reader, Type objectType,
            List<MessageComponent> existingValue, bool hasExistingValue, JsonSerializer serializer)
        {
            if (reader.TokenType != JsonToken.StartArray)
            {
                return null;
            }

            List<MessageComponent> components = new();
            foreach (JToken token in JArray.Load(reader))
            {
                MessageComponent component = Parse(token);
                if (component != null)
                {
                    components.Add(component);
                }
            }

            return components;
        }

        public override void WriteJson(JsonWriter writer, List<MessageComponent> values, JsonSerializer serializer)
        {
            serializer.Serialize(writer, values);
        }
    }

    /// <summary>A single component field (Section.accessory, Label.component)</summary>
    internal class SingleComponentConverter : JsonConverter<MessageComponent>
    {
        public override MessageComponent ReadJson(JsonReader reader, Type objectType, MessageComponent existingValue,
            bool hasExistingValue, JsonSerializer serializer)
        {
            return reader.TokenType == JsonToken.StartObject ? ComponentConverter.Parse(JObject.Load(reader)) : null;
        }

        public override void WriteJson(JsonWriter writer, MessageComponent value, JsonSerializer serializer)
        {
            // Serialize by runtime type, the declared type is abstract
            serializer.Serialize(writer, value, value?.GetType());
        }
    }
}
