using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace CordSharp.DiscordTypes.Gateway
{
    public enum StatusTypes
    {
        online,
        dnd,
        idle,
        invisible,
        offline
    }

    public enum ActivityType
    {
        Playing = 0,
        Streaming = 1,
        Listening = 2,
        Watching = 3,
        Custom = 4,
        Competing = 5
    }

    /// <summary>An activity a bot can set in its presence. Bots may only send name, type, url and state.</summary>
    public class Activity
    {
        public string name;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string state;

        public ActivityType type;

        /// <summary>Stream url, only used with <see cref="ActivityType.Streaming" /></summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string url;

        public Activity(string name, ActivityType type = ActivityType.Playing, string? state = null, string? url = null)
        {
            this.name = name;
            this.type = type;
            this.state = state;
            this.url = url;
        }

        /// <summary>A custom status, shown as plain text under the bot's name</summary>
        public static Activity CustomStatus(string text)
        {
            return new Activity("Custom Status", ActivityType.Custom, text);
        }
    }

    public class Presence
    {
        public List<Activity> activities;
        public bool afk;

        /// <summary>Unix time in milliseconds since the client went idle, null when not idle</summary>
        public long? since;

        [JsonConverter(typeof(StringEnumConverter))]
        public StatusTypes status;

        public Presence() : this(StatusTypes.online)
        {
        }

        public Presence(StatusTypes status = StatusTypes.online, List<Activity>? activities = null, bool afk = false,
            long? since = null)
        {
            this.activities = activities ?? new List<Activity>();
            this.status = status;
            this.afk = afk;
            this.since = since;
        }
    }
}
