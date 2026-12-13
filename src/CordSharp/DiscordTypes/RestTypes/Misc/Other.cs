using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class StageInstance : DiscordObject
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong channel_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        /// <summary>1 public (deprecated), 2 guild only</summary>
        public int privacy_level = 2;

        public string topic;
    }

    public class SoundboardSound
    {
        public bool available;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? emoji_id;

        public string emoji_name;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        public string name;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong sound_id;

        public User user;
        public double volume;
    }

    /// <summary>GUILD_SOUNDBOARD_SOUNDS_UPDATE and SOUNDBOARD_SOUNDS (the answer to op 31)</summary>
    public class SoundboardSoundsEvent
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        public List<SoundboardSound> soundboard_sounds;
    }

    /// <summary>GUILD_SOUNDBOARD_SOUND_DELETE</summary>
    public class SoundboardSoundDelete
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong sound_id;
    }

    public class Entitlement : DiscordObject
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong application_id;

        public bool? consumed;
        public bool deleted;
        public string ends_at;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong sku_id;

        public string starts_at;
        public int type;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? user_id;
    }

    public class Sku
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong application_id;

        public int flags;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public string name;
        public string slug;
        public int type;
    }

    public class ApplicationRoleConnectionMetadata
    {
        public string description;
        public string key;
        public string name;

        /// <summary>1-8, see Discord's application role connection metadata types</summary>
        public int type;
    }

    public class ApplicationCommandPermission
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public bool permission;

        /// <summary>1 role, 2 user, 3 channel</summary>
        public int type;
    }

    public class GuildApplicationCommandPermissions
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong application_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        /// <summary>The command id, or the application id for the defaults of all commands</summary>
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public List<ApplicationCommandPermission> permissions;
    }

    /// <summary>A guild from List Current User Guilds (partial)</summary>
    public class PartialGuild
    {
        public int? approximate_member_count;
        public List<string> features;
        public string icon;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public string name;
        public bool owner;
        public string permissions;
    }

    public class Application : DiscordObject
    {
        public int? approximate_guild_count;
        public string description;
        public int? flags;
        public string icon;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public string name;
        public User owner;

        /// <summary>Hex Ed25519 public key that signs interactions and webhook events sent over HTTP</summary>
        public string verify_key;

        /// <summary>Where Discord POSTs interactions; null when they come over the gateway</summary>
        public string interactions_endpoint_url;

        /// <summary>Where Discord POSTs webhook events</summary>
        public string event_webhooks_url;

        /// <summary>1 disabled, 2 enabled, 3 disabled by Discord (the endpoint failed too often or was inactive)</summary>
        public int? event_webhooks_status;

        /// <summary>The webhook event types the app subscribed to</summary>
        public List<string> event_webhooks_types;
    }
}
