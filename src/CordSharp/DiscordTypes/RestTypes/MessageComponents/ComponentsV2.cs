using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CordSharp.DiscordTypes.RestTypes
{
    // Components V2 (https://discord.com/developers/docs/components/reference). A message that uses them must set
    // MessageFlags.IS_COMPONENTS_V2 and can't have content or embeds; the components carry the whole message.

    /// <summary>A url (or attachment://name) for a thumbnail, gallery item or file</summary>
    public class UnfurledMediaItem
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string content_type;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? height;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string proxy_url;

        public string url;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? width;

        public UnfurledMediaItem(string url)
        {
            this.url = url;
        }
    }

    /// <summary>Text with one accessory (a button or thumbnail) next to it. Type 9.</summary>
    public class Section : MessageComponent
    {
        [JsonConverter(typeof(SingleComponentConverter))]
        public MessageComponent accessory;

        [JsonConverter(typeof(ComponentConverter))]
        public List<MessageComponent> components;

        public Section(List<MessageComponent> components, MessageComponent accessory) : base(null,
            ComponentTypes.Section)
        {
            this.components = components ?? new List<MessageComponent>();
            this.accessory = accessory;
        }
    }

    /// <summary>Markdown text. Type 10.</summary>
    public class TextDisplay : MessageComponent
    {
        public string content;

        public TextDisplay(string content) : base(null, ComponentTypes.TextDisplay)
        {
            this.content = content;
        }
    }

    /// <summary>A small image, used as a section accessory. Type 11.</summary>
    public class Thumbnail : MessageComponent
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string description;

        public UnfurledMediaItem media;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? spoiler;

        public Thumbnail(UnfurledMediaItem media, string? description = null, bool? spoiler = null) : base(null,
            ComponentTypes.Thumbnail)
        {
            this.media = media;
            this.description = description;
            this.spoiler = spoiler;
        }
    }

    public class MediaGalleryItem
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string description;

        public UnfurledMediaItem media;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? spoiler;

        public MediaGalleryItem(UnfurledMediaItem media, string? description = null, bool? spoiler = null)
        {
            this.media = media;
            this.description = description;
            this.spoiler = spoiler;
        }
    }

    /// <summary>1-10 images or videos in a grid. Type 12.</summary>
    public class MediaGallery : MessageComponent
    {
        public List<MediaGalleryItem> items;

        public MediaGallery(List<MediaGalleryItem> items) : base(null, ComponentTypes.MediaGallery)
        {
            this.items = items ?? new List<MediaGalleryItem>();
        }
    }

    /// <summary>An uploaded file, referenced as attachment://name. Type 13.</summary>
    public class FileComponent : MessageComponent
    {
        public UnfurledMediaItem file;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string name;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? size;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? spoiler;

        public FileComponent(UnfurledMediaItem file, bool? spoiler = null) : base(null, ComponentTypes.File)
        {
            this.file = file;
            this.spoiler = spoiler;
        }
    }

    public enum SeparatorSpacing
    {
        Small = 1,
        Large = 2
    }

    /// <summary>Vertical space, optionally with a line. Type 14.</summary>
    public class Separator : MessageComponent
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? divider;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public SeparatorSpacing? spacing;

        public Separator(bool? divider = null, SeparatorSpacing? spacing = null) : base(null,
            ComponentTypes.Separator)
        {
            this.divider = divider;
            this.spacing = spacing;
        }
    }

    /// <summary>A box around other components, like an embed. Type 17.</summary>
    public class Container : MessageComponent
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? accent_color;

        [JsonConverter(typeof(ComponentConverter))]
        public List<MessageComponent> components;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? spoiler;

        public Container(List<MessageComponent> components, int? accent_color = null, bool? spoiler = null) : base(
            null, ComponentTypes.Container)
        {
            this.components = components ?? new List<MessageComponent>();
            this.accent_color = accent_color;
            this.spoiler = spoiler;
        }
    }

    /// <summary>
    ///     A label and description around one modal input (text input, select, file upload, radio group, checkbox group
    ///     or checkbox). Type 18.
    /// </summary>
    public class Label : MessageComponent
    {
        [JsonConverter(typeof(SingleComponentConverter))]
        public MessageComponent component;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string description;

        public string label;

        public Label(string label, MessageComponent component, string? description = null) : base(null,
            ComponentTypes.Label)
        {
            this.label = label;
            this.component = component;
            this.description = description;
        }
    }

    /// <summary>A file picker in a modal. The submit carries the attachment ids in values. Type 19.</summary>
    public class FileUpload : MessageComponent
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? max_values;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? min_values;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? required;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<string> values;

        /// <summary>Up to 10 entries: image, video, audio or a file extension such as .png. Null allows any file.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<string> file_types;

        public FileUpload(string custom_id, int? min_values = null, int? max_values = null, bool? required = null,
            List<string>? file_types = null) : base(custom_id, ComponentTypes.FileUpload)
        {
            this.min_values = min_values;
            this.max_values = max_values;
            this.required = required;
            this.file_types = file_types;
        }
    }

    /// <summary>One choice in a RadioGroup or CheckboxGroup</summary>
    public class ChoiceOption
    {
        [JsonProperty("default", NullValueHandling = NullValueHandling.Ignore)]
        public bool? @default;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string description;

        public string label;
        public string value;

        public ChoiceOption(string label, string value, string? description = null, bool? @default = null)
        {
            this.label = label;
            this.value = value;
            this.description = description;
            this.@default = @default;
        }
    }

    /// <summary>
    ///     Pick exactly one of 2-10 options in a modal. Must sit in a Label. The submit carries the picked option's value
    ///     in value, null when nothing was picked. Type 21.
    /// </summary>
    public class RadioGroup : MessageComponent
    {
        public List<ChoiceOption> options;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? required;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string value;

        public RadioGroup(string custom_id, List<ChoiceOption> options, bool? required = null) : base(custom_id,
            ComponentTypes.RadioGroup)
        {
            this.options = options;
            this.required = required;
        }
    }

    /// <summary>
    ///     Tick any of 1-10 options in a modal. Must sit in a Label. The submit carries the ticked options' values in
    ///     values. Type 22.
    /// </summary>
    public class CheckboxGroup : MessageComponent
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? max_values;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? min_values;

        public List<ChoiceOption> options;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? required;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<string> values;

        public CheckboxGroup(string custom_id, List<ChoiceOption> options, int? min_values = null,
            int? max_values = null, bool? required = null) : base(custom_id, ComponentTypes.CheckboxGroup)
        {
            this.options = options;
            this.min_values = min_values;
            this.max_values = max_values;
            this.required = required;
        }
    }

    /// <summary>A single yes/no checkbox in a modal. Must sit in a Label. The submit carries the state in value. Type 23.</summary>
    public class Checkbox : MessageComponent
    {
        [JsonProperty("default", NullValueHandling = NullValueHandling.Ignore)]
        public bool? @default;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? value;

        public Checkbox(string custom_id, bool? @default = null) : base(custom_id, ComponentTypes.Checkbox)
        {
            this.@default = @default;
        }
    }

    /// <summary>A component type this library doesn't know yet. Keeps the raw JSON so it survives a round trip.</summary>
    public class UnknownComponent : MessageComponent
    {
        [JsonExtensionData] public IDictionary<string, JToken> data = new Dictionary<string, JToken>();

        public UnknownComponent() : base(null, null)
        {
        }
    }
}
