namespace CordSharp.Voice.Gateway
{
    internal class VoiceResume
    {
        public string channel_id;
        public int seq_ack;
        public string server_id;
        public string session_id;
        public string token;

        public VoiceResume(string server_id, string session_id, string token, int seq_ack, string channel_id)
        {
            this.server_id = server_id;
            this.session_id = session_id;
            this.token = token;
            this.seq_ack = seq_ack;
            this.channel_id = channel_id;
        }
    }
}