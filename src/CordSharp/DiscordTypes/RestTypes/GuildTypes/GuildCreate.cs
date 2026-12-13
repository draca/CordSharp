using System.Collections.Generic;
using CordSharp.DiscordTypes.Gateway;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class GuildCreate : Guild
    {
        public List<Channel> channels;
        public string joined_at;
        public bool large;
        public int member_count;
        public GuildMember[] members;
        public Presence[] presences;
        public List<Channel> threads;
        public bool? unavailable;
        public VoiceState[] voice_states;

        public GuildCreate(string joined_at, bool large, bool? unavailable, int member_count, VoiceState[] voice_states,
            GuildMember[] members, List<Channel> channels, List<Channel> threads, Presence[] presences, ulong id,
            string name) : base(id, name)
        {
            this.joined_at = joined_at;
            this.large = large;
            this.unavailable = unavailable;
            this.member_count = member_count;
            this.voice_states = voice_states;
            this.members = members;
            this.channels = channels;
            this.threads = threads;
            this.presences = presences;
        }
    }
}