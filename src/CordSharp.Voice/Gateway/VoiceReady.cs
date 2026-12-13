namespace CordSharp.Voice.Gateway
{
    internal class VoiceReady
    {
        public int heartbeat_interval;
        public string ip;
        public string[] modes;
        public int port;
        public uint ssrc;

        public VoiceReady(uint ssrc, string ip, int port, string[] modes, int heartbeat_interval)
        {
            this.ssrc = ssrc;
            this.ip = ip;
            this.port = port;
            this.modes = modes;
            this.heartbeat_interval = heartbeat_interval;
        }
    }
}