using Newtonsoft.Json;

namespace CordSharp.Voice.Gateway
{
    internal class DavePrepareEpoch
    {
        [JsonProperty("protocol_version")] public ushort ProtocolVersion { get; set; }

        [JsonProperty("epoch")] public ulong Epoch { get; set; }
    }
}