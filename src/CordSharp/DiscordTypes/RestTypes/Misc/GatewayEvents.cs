using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CordSharp.DiscordTypes.RestTypes
{
    /// <summary>GUILD_BAN_ADD / GUILD_BAN_REMOVE</summary>
    public class GuildBanEvent
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        public User user;
    }

    /// <summary>GUILD_EMOJIS_UPDATE</summary>
    public class GuildEmojisUpdate
    {
        public List<Emoji> emojis;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;
    }

    /// <summary>GUILD_STICKERS_UPDATE</summary>
    public class GuildStickersUpdate
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        public List<Sticker> stickers;
    }

    /// <summary>Events that only carry a guild (GUILD_INTEGRATIONS_UPDATE) or a guild and channel (WEBHOOKS_UPDATE)</summary>
    public class GuildChannelEvent
    {
        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? channel_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;
    }

    /// <summary>GUILD_MEMBERS_CHUNK, the answer to DiscordClient.RequestGuildMembers</summary>
    public class GuildMembersChunk
    {
        public int chunk_count;
        public int chunk_index;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        public List<GuildMember> members;
        public string nonce;

        /// <summary>Requested user ids that aren't in the guild</summary>
        public List<string> not_found;
    }

    /// <summary>MESSAGE_DELETE_BULK</summary>
    public class MessageDeleteBulk
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong channel_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        [JsonConverter(typeof(SnowflakeListConverter))]
        public List<ulong> ids;
    }

    /// <summary>MESSAGE_REACTION_REMOVE_ALL, and MESSAGE_REACTION_REMOVE_EMOJI (with <see cref="emoji" />)</summary>
    public class MessageReactionClear
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong channel_id;

        /// <summary>Only for MESSAGE_REACTION_REMOVE_EMOJI</summary>
        public Emoji emoji;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong message_id;
    }

    /// <summary>TYPING_START</summary>
    public class TypingStart
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong channel_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        public GuildMember member;
        public long timestamp;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong user_id;
    }

    /// <summary>VOICE_CHANNEL_STATUS_UPDATE: a voice channel's status text was set or cleared (undocumented)</summary>
    public class VoiceChannelStatusUpdate
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        /// <summary>The channel id</summary>
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        /// <summary>The new status, null when it was cleared</summary>
        public string status;
    }

    /// <summary>
    ///     VOICE_CHANNEL_START_TIME_UPDATE: a call started in a voice channel or the channel emptied (undocumented)
    /// </summary>
    public class VoiceChannelStartTimeUpdate
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        /// <summary>The channel id</summary>
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        /// <summary>Unix seconds when the current call started, null when nobody is in the channel</summary>
        public long? voice_start_time;

        [JsonIgnore]
        public DateTimeOffset? StartTime =>
            voice_start_time.HasValue ? DateTimeOffset.FromUnixTimeSeconds(voice_start_time.Value) : null;
    }

    /// <summary>VOICE_CHANNEL_EFFECT_SEND: someone sent an emoji reaction or soundboard sound in voice</summary>
    public class VoiceChannelEffect
    {
        public int? animation_id;
        public int? animation_type;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong channel_id;

        public Emoji emoji;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? sound_id;

        public double? sound_volume;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong user_id;
    }

    /// <summary>PRESENCE_UPDATE. The bot doesn't request the presence intent, so this only arrives if it is enabled.</summary>
    public class PresenceUpdate
    {
        public JArray activities;
        public JObject client_status;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        public string status;

        /// <summary>Only the id is guaranteed</summary>
        public User user;
    }
}
