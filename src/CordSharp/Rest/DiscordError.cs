using System.Net;
using System.Net.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CordSharp.Rest
{
    /// <summary>
    ///     The error body Discord sends with a failed request: a numeric <see cref="code" /> (for example 50013,
    ///     missing permissions), a <see cref="message" /> and, for invalid form bodies, the per-field
    ///     <see cref="errors" />.
    /// </summary>
    public class DiscordError
    {
        public int code;
        public JObject errors;
        public string message;

        [JsonIgnore] public HttpStatusCode Status { get; private set; }

        /// <summary>The error in a failed response, or null when the request succeeded.</summary>
        public static DiscordError FromResponse(HttpResponseMessage response)
        {
            if (response == null)
            {
                return new DiscordError { Status = HttpStatusCode.ServiceUnavailable, message = "No response" };
            }

            if (response.IsSuccessStatusCode)
            {
                return null;
            }

            DiscordError error = null;
            try
            {
                // Doesn't block: DiscordRest sends with the default completion option, so the body is already
                // buffered in memory and the read completes synchronously
                string body = response.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                if (!string.IsNullOrWhiteSpace(body) && body.TrimStart().StartsWith("{"))
                {
                    error = JsonConvert.DeserializeObject<DiscordError>(body);
                }
            }
            catch
            {
                // Not JSON (Cloudflare, proxies), fall back to the status
            }

            error ??= new DiscordError { message = response.ReasonPhrase };
            error.Status = response.StatusCode;
            return error;
        }

        public override string ToString()
        {
            string details = errors != null ? " " + errors.ToString(Formatting.None) : "";
            return $"{(int)Status} {code}: {message}{details}";
        }
    }

    public static class DiscordErrorExtensions
    {
        /// <summary>No server in common with the user</summary>
        public const int NoMutualGuilds = 50278;

        /// <summary>The user does not take DMs from the bot: closed to server members, or blocked</summary>
        public const int CannotMessageUser = 50007;

        /// <summary>The bot opened DMs too fast</summary>
        public const int OpeningDmsTooFast = 40003;

        /// <summary>Parses Discord's error body. Null when the request succeeded.</summary>
        public static DiscordError GetDiscordError(this HttpResponseMessage response)
        {
            return DiscordError.FromResponse(response);
        }
    }
}
