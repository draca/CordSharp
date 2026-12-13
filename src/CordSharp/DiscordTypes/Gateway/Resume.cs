namespace CordSharp.DiscordTypes.Gateway
{
    internal class Resume
    {
        public int seq;
        public string session_id;
        public string token;

        public Resume(string token, string session_id, int seq)
        {
            this.token = token;
            this.session_id = session_id;
            this.seq = seq;
        }
    }
}