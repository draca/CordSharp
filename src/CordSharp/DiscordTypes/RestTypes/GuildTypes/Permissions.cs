using System;
using System.Collections.Generic;
using System.Linq;

namespace CordSharp.DiscordTypes.RestTypes
{
    /// <summary>
    ///     Permission bits. 64-bit: bits from 32 up didn't exist before, because the enum was an int and
    ///     <c>1 &lt;&lt; 32</c> wrapped around to 1.
    /// </summary>
    [Flags]
    public enum Permissions : ulong
    {
        None = 0,
        CREATE_INSTANT_INVITE = 1UL << 0,
        KICK_MEMBERS = 1UL << 1,
        BAN_MEMBERS = 1UL << 2,
        ADMINISTRATOR = 1UL << 3,
        MANAGE_CHANNELS = 1UL << 4,
        MANAGE_GUILD = 1UL << 5,
        ADD_REACTIONS = 1UL << 6,
        VIEW_AUDIT_LOG = 1UL << 7,
        PRIORITY_SPEAKER = 1UL << 8,
        STREAM = 1UL << 9,
        VIEW_CHANNEL = 1UL << 10,
        SEND_MESSAGES = 1UL << 11,
        SEND_TTS_MESSAGES = 1UL << 12,
        MANAGE_MESSAGES = 1UL << 13,
        EMBED_LINKS = 1UL << 14,
        ATTACH_FILES = 1UL << 15,
        READ_MESSAGE_HISTORY = 1UL << 16,
        MENTION_EVERYONE = 1UL << 17,
        USE_EXTERNAL_EMOJIS = 1UL << 18,
        VIEW_GUILD_INSIGHTS = 1UL << 19,
        CONNECT = 1UL << 20,
        SPEAK = 1UL << 21,
        MUTE_MEMBERS = 1UL << 22,
        DEAFEN_MEMBERS = 1UL << 23,
        MOVE_MEMBERS = 1UL << 24,
        USE_VAD = 1UL << 25,
        CHANGE_NICKNAME = 1UL << 26,
        MANAGE_NICKNAMES = 1UL << 27,
        MANAGE_ROLES = 1UL << 28,
        MANAGE_WEBHOOKS = 1UL << 29,
        MANAGE_GUILD_EXPRESSIONS = 1UL << 30,
        USE_APPLICATION_COMMANDS = 1UL << 31,
        REQUEST_TO_SPEAK = 1UL << 32,
        MANAGE_EVENTS = 1UL << 33,
        MANAGE_THREADS = 1UL << 34,
        CREATE_PUBLIC_THREADS = 1UL << 35,
        CREATE_PRIVATE_THREADS = 1UL << 36,
        USE_EXTERNAL_STICKERS = 1UL << 37,
        SEND_MESSAGES_IN_THREADS = 1UL << 38,
        USE_EMBEDDED_ACTIVITIES = 1UL << 39,
        MODERATE_MEMBERS = 1UL << 40,
        VIEW_CREATOR_MONETIZATION_ANALYTICS = 1UL << 41,
        USE_SOUNDBOARD = 1UL << 42,
        CREATE_GUILD_EXPRESSIONS = 1UL << 43,
        CREATE_EVENTS = 1UL << 44,
        USE_EXTERNAL_SOUNDS = 1UL << 45,
        SEND_VOICE_MESSAGES = 1UL << 46,
        SET_VOICE_CHANNEL_STATUS = 1UL << 48,
        SEND_POLLS = 1UL << 49,
        USE_EXTERNAL_APPS = 1UL << 50,
        PIN_MESSAGES = 1UL << 51,
        BYPASS_SLOWMODE = 1UL << 52,

        All = ulong.MaxValue
    }

    public static class PremissiondUtil
    {
        public static bool hasPremission(string premissions, Permissions mask)
        {
            bool suc = ulong.TryParse(premissions, out ulong result);

            if (suc)
            {
                return (result & (ulong)mask) > 0;
            }

            return false;
        }

        public static Permissions Parse(string permissions)
        {
            return ulong.TryParse(permissions, out ulong value) ? (Permissions)value : Permissions.None;
        }

        /// <summary>The member's permissions in the guild: @everyone plus all their roles. Owners and admins get all.</summary>
        public static Permissions ComputeBase(Guild guild, GuildMember member)
        {
            if (guild == null || member?.user == null)
            {
                return Permissions.None;
            }

            if (guild.owner_id == member.user.id)
            {
                return Permissions.All;
            }

            List<Role> roles = guild.roles ?? new List<Role>();
            // The @everyone role has the guild's id
            Permissions permissions = Parse(roles.FirstOrDefault(r => r.id == guild.id)?.permissions);
            foreach (Role role in roles)
            {
                if (member.roles != null && member.roles.Contains(role.id))
                {
                    permissions |= Parse(role.permissions);
                }
            }

            return (permissions & Permissions.ADMINISTRATOR) != 0 ? Permissions.All : permissions;
        }

        /// <summary>
        ///     The member's permissions in a channel: the base permissions with the channel's overwrites applied in
        ///     Discord's order (@everyone, then roles, then the member). For a thread pass the parent channel.
        /// </summary>
        public static Permissions Compute(Guild guild, GuildMember member, Channel channel)
        {
            Permissions permissions = ComputeBase(guild, member);
            if (permissions == Permissions.All || channel?.permission_overwrites == null)
            {
                return permissions;
            }

            List<PermissionOverwrite> overwrites = channel.permission_overwrites;

            PermissionOverwrite everyone = overwrites.FirstOrDefault(o => o.type == OverwriteType.Role && o.id == guild.id);
            if (everyone != null)
            {
                permissions &= ~Parse(everyone.deny);
                permissions |= Parse(everyone.allow);
            }

            Permissions allow = Permissions.None;
            Permissions deny = Permissions.None;
            foreach (PermissionOverwrite overwrite in overwrites)
            {
                if (overwrite.type == OverwriteType.Role && overwrite.id != guild.id && member.roles != null &&
                    member.roles.Contains(overwrite.id))
                {
                    allow |= Parse(overwrite.allow);
                    deny |= Parse(overwrite.deny);
                }
            }

            permissions &= ~deny;
            permissions |= allow;

            PermissionOverwrite memberOverwrite =
                overwrites.FirstOrDefault(o => o.type == OverwriteType.Member && o.id == member.user.id);
            if (memberOverwrite != null)
            {
                permissions &= ~Parse(memberOverwrite.deny);
                permissions |= Parse(memberOverwrite.allow);
            }

            return permissions;
        }
    }
}
