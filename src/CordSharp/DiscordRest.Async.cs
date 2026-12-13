using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CordSharp.DiscordTypes;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Rest;

namespace CordSharp
{
    /// <summary>The result of an async request: the response, the parsed body and Discord's error if it failed</summary>
    public sealed class DiscordResponse<T>
    {
        public DiscordResponse(HttpResponseMessage response, T value)
        {
            Response = response;
            Value = value;
        }

        public HttpResponseMessage Response { get; }

        /// <summary>The parsed body, default when the request failed</summary>
        public T Value { get; }

        public bool IsSuccess => Response.IsSuccessStatusCode;

        /// <summary>Discord's error body, null on success</summary>
        public DiscordError Error => Response.GetDiscordError();
    }

    /// <summary>
    ///     The generic request methods every endpoint is built on. Any endpoint without its own method can be called
    ///     with <see cref="RequestAsync{T}" />.
    /// </summary>
    public partial class DiscordRest
    {
        /// <summary>Sends any request: <paramref name="body" /> is serialized to JSON, files are sent as multipart.</summary>
        public async Task<DiscordResponse<T>> RequestAsync<T>(HttpMethod method, string route, object? body = null,
            List<FormPart>? files = null, string? reason = null, CancellationToken ct = default)
        {
            HttpResponseMessage response =
                await SendRequestAsync(method, route, Serialize(body), files, reason, ct);
            T value = default;
            if (response.IsSuccessStatusCode)
            {
                value = Deserialize<T>(await response.Content.ReadAsStringAsync(ct));
            }

            return new DiscordResponse<T>(response, value);
        }

        public Task<HttpResponseMessage> RequestAsync(HttpMethod method, string route, object? body = null,
            List<FormPart>? files = null, string? reason = null, CancellationToken ct = default)
        {
            return SendRequestAsync(method, route, Serialize(body), files, reason, ct);
        }
    }
}
