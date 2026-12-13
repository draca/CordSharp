using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class SnowflakeConverter : JsonConverter<ulong>
    {
        public override ulong ReadJson(JsonReader reader, Type objectType, ulong existingValue, bool hasExistingValue,
            JsonSerializer serializer)
        {
            string? val = (string?)reader.Value?.ToString();

            if (val == null)
            {
                return 0;
            }

            ulong oulong = 0;

            ulong.TryParse(val, out oulong);

            return oulong;
        }

        public override void WriteJson(JsonWriter writer, ulong value, JsonSerializer serializer)
        {
            writer.WriteValue(value.ToString());
        }
    }

    public class SnowflakeConverterNull : JsonConverter<ulong?>
    {
        public override ulong? ReadJson(JsonReader reader, Type objectType, ulong? existingValue, bool hasExistingValue,
            JsonSerializer serializer)
        {
            string? val = (string?)reader.Value?.ToString();

            if (val == null)
            {
                return null;
            }

            ulong oulong;

            bool suc = ulong.TryParse(val, out oulong);

            if (!suc)
            {
                return null;
            }

            return oulong;
        }

        public override void WriteJson(JsonWriter writer, ulong? value, JsonSerializer serializer)
        {
            // A missing snowflake is null, not "" (which Discord rejects as an invalid snowflake)
            if (value.HasValue)
            {
                writer.WriteValue(value.Value.ToString());
            }
            else
            {
                writer.WriteNull();
            }
        }
    }

    public class SnowflakeArrayConverter : JsonConverter<ulong[]?>
    {
        public override ulong[]? ReadJson(JsonReader reader, Type objectType, ulong[]? existingValue,
            bool hasExistingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.StartArray)
            {
                List<ulong> oulong = new();
                reader.Read();
                while (reader.TokenType == JsonToken.String)
                {
                    string? value = (string?)reader.Value;
                    if (value == null)
                    {
                        return null;
                    }

                    ulong outp;
                    bool suc = ulong.TryParse(value, out outp);
                    if (suc)
                    {
                        oulong.Add(outp);
                    }

                    reader.Read();
                }

                return oulong.ToArray();
            }

            return null;
        }

        public override void WriteJson(JsonWriter writer, ulong[]? values, JsonSerializer serializer)
        {
            List<string> oulong = new();

            if (values == null)
            {
                writer.WriteNull();
            }
            else
            {
                writer.WriteStartArray();
                foreach (ulong value in values)
                {
                    writer.WriteValue(value.ToString());
                }

                writer.WriteEndArray();
            }
        }
    }

    public class SnowflakeListConverter : JsonConverter<List<ulong>?>
    {
        public override List<ulong>? ReadJson(JsonReader reader, Type objectType, List<ulong>? existingValue,
            bool hasExistingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.StartArray)
            {
                List<ulong> oulong = new();
                reader.Read();
                while (reader.TokenType != JsonToken.EndArray && reader.TokenType != JsonToken.None)
                {
                    if ((reader.TokenType == JsonToken.String || reader.TokenType == JsonToken.Integer)
                        && ulong.TryParse(reader.Value?.ToString(), out ulong value))
                    {
                        oulong.Add(value);
                    }

                    reader.Read();
                }

                return oulong;
            }

            return null;
        }

        public override void WriteJson(JsonWriter writer, List<ulong>? values, JsonSerializer serializer)
        {
            List<string> oulong = new();

            if (values == null)
            {
                writer.WriteNull();
            }
            else
            {
                writer.WriteStartArray();
                foreach (ulong value in values)
                {
                    writer.WriteValue(value.ToString());
                }

                writer.WriteEndArray();
            }
        }
    }
}