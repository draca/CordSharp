namespace CordSharp.DiscordTypes.Gateway
{
    public class GatewayPacketD<dType> : GatewayPacket
    {
        public dType d;
    }

    public class GatewayPacket
    {
        public GatewayOpCode op;
        public int? s;
        public string t;
    }
}