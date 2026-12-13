namespace CordSharp.Voice.Gateway
{
    internal class VoiceHello
    {
        public double heartbeat_interval;
        public int v;

        public VoiceHello(double heartbeat_interval, int v)
        {
            this.heartbeat_interval = heartbeat_interval;
            this.v = v;
        }
    }
}