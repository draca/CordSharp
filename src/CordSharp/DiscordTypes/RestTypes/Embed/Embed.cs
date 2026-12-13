using System.Collections.Generic;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class Embed : DiscordObject
    {
        public EmbedAuthor author;
        public int? color;
        public string description;
        public List<EmbedField> fields;
        public EmbedFooter footer;
        public EmbedImage image;
        public EmbedProvider provider;
        public EmbedThumbnail thumbnail;
        public string timestamp;
        public string title;
        public string type;
        public string url;
        public EmbedImage video;

        public Embed(string? title = null, string? type = null, string? description = null, string? url = null,
            string? timestamp = null, int? color = null, EmbedFooter? footer = null,
            EmbedImage? image = null, EmbedThumbnail? thumbnail = null, EmbedImage? video = null,
            EmbedProvider? provider = null, EmbedAuthor? author = null, List<EmbedField>? fields = null)
        {
            this.title = title;
            this.type = type;
            this.description = description;
            this.url = url;
            this.timestamp = timestamp;
            this.color = color;
            this.footer = footer;
            this.image = image;
            this.thumbnail = thumbnail;
            this.video = video;
            this.provider = provider;
            this.author = author;
            this.fields = fields;
        }
    }
}