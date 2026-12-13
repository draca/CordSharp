using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CordSharp.DiscordTypes
{
    /// <summary>
    ///     Base of the main Discord models. Fields Discord sends that the model has no member for are kept in
    ///     <see cref="ExtensionData" /> instead of being dropped, so a field Discord adds can be used before the library
    ///     models it.
    /// </summary>
    public abstract class DiscordObject
    {
        /// <summary>
        ///     The fields without a member, by their wire name; null when there were none. Written back out when the
        ///     object is serialized.
        /// </summary>
        [JsonExtensionData]
        public IDictionary<string, JToken> ExtensionData { get; set; }
    }
}
