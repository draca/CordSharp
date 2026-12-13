namespace CordSharp.Voice.Gateway
{
    internal class VoiceHeartbeat
    {
        public int? seq_ack;
        public int t;

        public VoiceHeartbeat(int t, int? seq_ack)
        {
            this.t = t;
            this.seq_ack = seq_ack;
        }
    }
}