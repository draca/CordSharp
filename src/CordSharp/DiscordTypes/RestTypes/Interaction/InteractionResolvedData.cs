using System.Collections.Generic;

namespace CordSharp.DiscordTypes.RestTypes
{
    /// <summary>
    ///     Objects referenced by command options and select menus, keyed by their id (as a string). Members have no
    ///     user field, it is in <see cref="users" /> under the same id.
    /// </summary>
    public class InteractionResolvedData
    {
        public Dictionary<string, Attachment> attachments;
        public Dictionary<string, Channel> channels;
        public Dictionary<string, GuildMember> members;
        public Dictionary<string, Message> messages;
        public Dictionary<string, Role> roles;
        public Dictionary<string, User> users;
    }
}
