using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class Message : DiscordObject
    {
        /// <summary>Which mentions ping (outbound). DiscordRest fills in DefaultAllowedMentions when this is null.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public AllowedMentions allowed_mentions;

        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? application_id;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<Attachment> attachments;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string edited_timestamp;

        /// <summary>A combination of <see cref="MessageFlags" /></summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? flags;

        /// <summary>Only on gateway events, REST messages have no guild_id</summary>
        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? guild_id;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public MessageInteractionMetadata interaction_metadata;

        /// <summary>The author's member data, only on gateway events in guilds (without the user field)</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public GuildMember member;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ChannelMention> mention_channels;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? mention_everyone;

        [JsonConverter(typeof(SnowflakeListConverter))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ulong> mention_roles;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<User> mentions;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<MessageSnapshot> message_snapshots;

        /// <summary>Sent back in MESSAGE_CREATE to confirm a message was sent. With enforce_nonce, deduplicates sends.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string nonce;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? enforce_nonce;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? pinned;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Poll poll;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? position;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<Reaction> reactions;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? tts;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public MessageType? type;

        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? webhook_id;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public User author;

        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? channel_id;

        [JsonConverter(typeof(ComponentConverter))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<MessageComponent>? components;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string content;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<Embed>? embeds;

        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? id;

        /// <summary>Makes this message a reply (outbound), or says what it replies to (inbound).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public MessageReference message_reference;

        /// <summary>The message this one replies to. Only sent by Discord, ignored when creating a message.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Message referenced_message;

        [JsonConverter(typeof(SnowflakeListConverter))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ulong> sticker_ids;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<StickerItem> sticker_items;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Channel thread;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string timestamp;

        public Message(ulong? id = null, ulong? channel_id = null, User? author = null, string? timestamp = null,
            string? content = null, List<Embed>? embeds = null,
            List<MessageComponent>? components = null, MessageReference? messageReference = null,
            List<Attachment>? attachments = null,
            List<StickerItem>? sticker_items = null, List<ulong>? sticker_ids = null)
        {
            this.id = id;
            this.channel_id = channel_id;
            this.timestamp = timestamp;
            this.author = author;
            this.content = content;
            this.embeds = embeds;
            this.components = components;
            message_reference = messageReference;
            this.attachments = attachments;
            this.sticker_items = sticker_items;
            this.sticker_ids = sticker_ids;
        }

        [JsonIgnore] public MessageFlags Flags => (MessageFlags)(flags ?? 0);

        public bool HasFlag(MessageFlags flag)
        {
            return (Flags & flag) == flag;
        }

        public string GetJumpUrl(ulong guild_id)
        {
            return $"https://discord.com/channels/{guild_id}/{channel_id}/{id}";
        }
    }
}