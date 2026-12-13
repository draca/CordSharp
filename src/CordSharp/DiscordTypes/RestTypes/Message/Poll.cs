using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class PollMedia
    {
        /// <summary>Only for answers: a custom emoji by id, or a unicode emoji by name</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Emoji emoji;

        public string text;

        public PollMedia(string text, Emoji? emoji = null)
        {
            this.text = text;
            this.emoji = emoji;
        }
    }

    public class PollAnswer
    {
        /// <summary>Set by Discord, starting at 1. Leave null when creating a poll.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? answer_id;

        public PollMedia poll_media;

        public PollAnswer(PollMedia poll_media, int? answer_id = null)
        {
            this.poll_media = poll_media;
            this.answer_id = answer_id;
        }
    }

    public class PollAnswerCount
    {
        public int count;
        public int id;
        public bool me_voted;
    }

    public class PollResults
    {
        public List<PollAnswerCount> answer_counts;

        /// <summary>False while votes are still being counted</summary>
        public bool is_finalized;
    }

    /// <summary>
    ///     A poll on a message. To create one set <see cref="question" />, <see cref="answers" /> (max 10) and
    ///     <see cref="duration" /> (hours, max 768) and send it as <c>Message.poll</c>. Discord answers with
    ///     <see cref="expiry" /> and <see cref="results" /> instead of duration.
    /// </summary>
    public class Poll : DiscordObject
    {
        public bool allow_multiselect;
        public List<PollAnswer> answers;

        /// <summary>Hours the poll runs. Only sent when creating it.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? duration;

        /// <summary>ISO8601 time the poll ends. Only received.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string expiry;

        /// <summary>1 is the only layout</summary>
        public int layout_type = 1;

        public PollMedia question;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public PollResults results;

        public Poll(PollMedia question, List<PollAnswer> answers, int? duration = 24, bool allow_multiselect = false)
        {
            this.question = question;
            this.answers = answers ?? new List<PollAnswer>();
            this.duration = duration;
            this.allow_multiselect = allow_multiselect;
        }

        /// <summary>A text poll with one answer per string</summary>
        public static Poll Create(string question, IEnumerable<string> answers, int hours = 24,
            bool allowMultiselect = false)
        {
            List<PollAnswer> list = new();
            foreach (string answer in answers)
            {
                list.Add(new PollAnswer(new PollMedia(answer)));
            }

            return new Poll(new PollMedia(question), list, hours, allowMultiselect);
        }
    }

    /// <summary>MESSAGE_POLL_VOTE_ADD / MESSAGE_POLL_VOTE_REMOVE</summary>
    public class PollVote
    {
        public int answer_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong channel_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong message_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong user_id;
    }
}
