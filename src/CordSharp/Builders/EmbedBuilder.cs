using System;
using System.Collections.Generic;
using System.Globalization;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.Builders
{
    public static class EmbedColors
    {
        public const uint Blurple = 0x5865F2;
        public const uint Green = 0x57F287;
        public const uint Yellow = 0xFEE75C;
        public const uint Gold = 0xF1C40F;
        public const uint Red = 0xED4245;
        public const uint Grey = 0x95A5A6;
    }

    public class EmbedBuilder
    {
        // Discord embed limits: https://discord.com/developers/docs/resources/message#embed-object-embed-limits
        public const int TitleLimit = 256;
        public const int DescriptionLimit = 4096;
        public const int FieldNameLimit = 256;
        public const int FieldValueLimit = 1024;
        public const int FieldCountLimit = 25;
        public const int FooterLimit = 2048;
        public const int AuthorLimit = 256;
        public const int TotalLimit = 6000;

        // Discord rejects empty field names/values; a zero-width space renders as blank.
        private const string Blank = "​";

        private readonly List<EmbedField> fields = new();

        public string Title { get; set; } = null;
        public string Url { get; set; } = null;
        public string Description { get; set; } = null;
        public uint Color { get; set; } = 0;
        public string ImageUrl { get; set; } = null;
        public string ThumbnailUrl { get; set; }
        public string FooterText { get; set; } = null;
        public string AuthorName { get; set; } = null;
        public DateTime? Timestamp { get; set; } = null;

        public Embed Build()
        {
            EmbedImage image = null;

            if (ImageUrl != null)
            {
                image = new EmbedImage();
                image.url = ImageUrl;
            }

            EmbedThumbnail thumbnail = null;
            if (ThumbnailUrl != null)
            {
                thumbnail = new EmbedThumbnail();
                thumbnail.url = ThumbnailUrl;
            }

            EmbedFooter footer = string.IsNullOrEmpty(FooterText)
                ? null
                : new EmbedFooter { text = Truncate(FooterText, FooterLimit) };

            EmbedAuthor author = string.IsNullOrEmpty(AuthorName)
                ? null
                : new EmbedAuthor { name = Truncate(AuthorName, AuthorLimit) };

            List<EmbedField> outFields = new();
            foreach (EmbedField field in fields)
            {
                if (outFields.Count >= FieldCountLimit)
                {
                    break;
                }

                outFields.Add(new EmbedField(
                    string.IsNullOrWhiteSpace(field.Name) ? Blank : Truncate(field.Name, FieldNameLimit),
                    string.IsNullOrWhiteSpace(field.Value) ? Blank : Truncate(field.Value, FieldValueLimit),
                    field.IsInline));
            }

            // The combined text of an embed is capped too; drop trailing fields rather than have Discord reject it.
            string title = Truncate(Title, TitleLimit);
            string description = string.IsNullOrEmpty(Description) ? null : Truncate(Description, DescriptionLimit);
            int total = (title?.Length ?? 0) + (description?.Length ?? 0) + (footer?.text?.Length ?? 0) +
                        (author?.name?.Length ?? 0);
            foreach (EmbedField field in outFields)
            {
                total += field.Name.Length + field.Value.Length;
            }

            while (total > TotalLimit && outFields.Count > 0)
            {
                EmbedField last = outFields[^1];
                total -= last.Name.Length + last.Value.Length;
                outFields.RemoveAt(outFields.Count - 1);
            }

            string timestamp = Timestamp?.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

            return new Embed(title, url: Url, fields: outFields, description: description,
                color: (int)Color, image: image, thumbnail: thumbnail, footer: footer, author: author,
                timestamp: timestamp);
        }

        public EmbedBuilder AddField(Action<EmbedField> init)
        {
            EmbedField? t = new();
            init(t);
            fields.Add(t);
            return this;
        }

        public EmbedBuilder AddField(string name, string value, bool inline = false)
        {
            fields.Add(new EmbedField(name, value, inline));
            return this;
        }

        /// <summary>Joins lines, dropping whole lines (with an "…and N more" note) instead of cutting mid-line.</summary>
        public static string JoinWithinLimit(IReadOnlyList<string> lines, int limit = FieldValueLimit)
        {
            string result = "";
            for (int i = 0; i < lines.Count; i++)
            {
                string candidate = result == "" ? lines[i] : result + "\n" + lines[i];
                string moreNote = $"\n*…and {lines.Count - i - 1} more*";
                bool isLast = i == lines.Count - 1;

                if (candidate.Length > limit || (!isLast && candidate.Length + moreNote.Length > limit))
                {
                    return result + $"\n*…and {lines.Count - i} more*";
                }

                result = candidate;
            }

            return result;
        }

        /// <summary>User mentions, one per line, kept within the field value limit.</summary>
        public static string MentionList(IEnumerable<ulong> userIds, int limit = FieldValueLimit)
        {
            List<string> lines = new();
            foreach (ulong id in userIds)
            {
                lines.Add($"<@{id}>");
            }

            return JoinWithinLimit(lines, limit);
        }

        public static string Truncate(string text, int limit)
        {
            if (text == null || text.Length <= limit)
            {
                return text;
            }

            return text[..(limit - 1)] + "…";
        }
    }
}
