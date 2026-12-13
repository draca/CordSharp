namespace CordSharp.DiscordTypes.RestTypes
{
    public class DiscordThread
    {
        public bool? archived;
        public int? auto_archive_duration;
        public int? flags;
        public bool? invitable;
        public bool? locked;
        public string name;
        public int? rate_limit_per_user;
        public ChannelType? type;

        public DiscordThread(string name, bool? archived = null, int? auto_archive_duration = null, bool? locked = null,
            bool? invitable = null, int? rate_limit_per_user = null, int? flags = null, ChannelType? type = null)
        {
            this.name = name;
            this.archived = archived;
            this.auto_archive_duration = auto_archive_duration;
            this.locked = locked;
            this.invitable = invitable;
            this.rate_limit_per_user = rate_limit_per_user;
            this.flags = flags;
            this.type = type;
        }
    }
}