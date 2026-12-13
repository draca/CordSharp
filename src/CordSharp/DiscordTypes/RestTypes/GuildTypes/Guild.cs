using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class Guild : DiscordObject
    {
        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? afk_channel_id;

        public int? afk_timeout;
        public string banner;
        public int? default_message_notifications;
        public string description;
        public List<Emoji> emojis;
        public int? explicit_content_filter;
        public List<string> features;
        public string icon;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public int? max_members;
        public int? mfa_level;
        public string name;
        public bool? nsfw;
        public int? nsfw_level;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong owner_id;

        public string preferred_locale;
        public int? premium_subscription_count;
        public int? premium_tier;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? public_updates_channel_id;

        public List<Role> roles;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? rules_channel_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? safety_alerts_channel_id;

        public List<Sticker> stickers;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? system_channel_id;

        public int? system_channel_flags;
        public string vanity_url_code;
        public int? verification_level;

        public Guild(ulong id, string name)
        {
            this.id = id;
            this.name = name;
        }

        public override string ToString()
        {
            return $"{name} ({id})";
        }

        public bool IsMemberAdmin(GuildMember member)
        {
            bool isAdmin = owner_id == member.Id || (roles ?? new List<Role>()).Any(x =>
                member.roles != null && member.roles.Contains(x.id) &&
                PremissiondUtil.hasPremission(x.permissions, Permissions.ADMINISTRATOR));

            return isAdmin;
        }

        /// <summary>The member's guild-wide permissions (see <see cref="PremissiondUtil.ComputeBase" />)</summary>
        public Permissions GetPermissions(GuildMember member)
        {
            return PremissiondUtil.ComputeBase(this, member);
        }

        /// <summary>The member's permissions in a channel (see <see cref="PremissiondUtil.Compute" />)</summary>
        public Permissions GetPermissions(GuildMember member, Channel channel)
        {
            return PremissiondUtil.Compute(this, member, channel);
        }
    }
}
