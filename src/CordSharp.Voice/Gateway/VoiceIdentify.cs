namespace CordSharp.Voice.Gateway
{
    public class VoiceIdentify
    {
        public string channel_id;
        public int? max_dave_protocol_version;
        public string server_id;
        public string session_id;
        public string token;
        public string user_id;

        public VoiceIdentify(string server_id, string user_id, string session_id, string token, string channel_id,
            int? max_dave_protocol_version)
        {
            this.server_id = server_id;
            this.user_id = user_id;
            this.session_id = session_id;
            this.token = token;
            this.channel_id = channel_id;
            this.max_dave_protocol_version = max_dave_protocol_version;
        }
    }
}