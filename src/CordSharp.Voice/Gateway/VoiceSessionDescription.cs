namespace CordSharp.Voice.Gateway
{
    internal class VoiceSessionDescription
    {
        public ushort dave_protocol_version;
        public string mode;
        public byte[] secret_key;

        public VoiceSessionDescription(string mode, byte[] secret_key, ushort dave_protocol_version)
        {
            this.mode = mode;
            this.secret_key = secret_key;
            this.dave_protocol_version = dave_protocol_version;
        }
    }
}