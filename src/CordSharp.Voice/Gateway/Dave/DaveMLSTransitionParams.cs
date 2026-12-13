using Newtonsoft.Json;

namespace CordSharp.Voice.Gateway
{
    public class DaveMLSTransitionParams
    {
        [JsonProperty("transition_id")] public ushort TransitionId { get; set; }
    }
}