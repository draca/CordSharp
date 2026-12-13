namespace CordSharp.Voice.Gateway
{
    public class ProtocolData
    {
        public string adress;
        public string mode;
        public int port;

        public ProtocolData(string adress, int port, string mode)
        {
            this.adress = adress;
            this.port = port;
            this.mode = mode;
        }
    }

    public class SelectProtocol
    {
        public ProtocolData data;
        public string protocol;

        public SelectProtocol(string protocol, ProtocolData data)
        {
            this.protocol = protocol;
            this.data = data;
        }
    }
}