using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;

namespace CordSharp.AspNetCore
{
    /// <summary>
    ///     The URLs Discord POSTs to, for a <see cref="DiscordHttpReceiver" />. Set them in the Developer Portal:
    ///     General Information -> Interactions Endpoint URL, and Webhooks -> Endpoint URL with Events turned on.
    ///     <code>
    ///     app.MapDiscordInteractions("/discord/interactions", receiver);
    ///     app.MapDiscordEvents("/discord/events", receiver);
    ///     </code>
    ///     The endpoints need no authentication: the receiver checks Discord's signature on the raw body. Leave them out
    ///     of rate limits meant for anonymous clients, Discord's requests come from few addresses.
    /// </summary>
    public static class DiscordEndpoints
    {
        /// <summary>Interactions carry resolved members, messages and attachments: more than a typical small limit</summary>
        public const long DefaultMaxBodyBytes = 1024 * 1024;

        /// <summary>POST <paramref name="pattern" />: interactions (Interactions Endpoint URL)</summary>
        public static IEndpointConventionBuilder MapDiscordInteractions(this IEndpointRouteBuilder endpoints,
            string pattern, DiscordHttpReceiver receiver, long maxBodyBytes = DefaultMaxBodyBytes)
        {
            ArgumentNullException.ThrowIfNull(receiver);
            return endpoints.MapPost(pattern,
                context => HandleAsync(context, receiver.HandleInteractionAsync, maxBodyBytes));
        }

        /// <summary>POST <paramref name="pattern" />: webhook events (Event Webhooks URL)</summary>
        public static IEndpointConventionBuilder MapDiscordEvents(this IEndpointRouteBuilder endpoints,
            string pattern, DiscordHttpReceiver receiver, long maxBodyBytes = DefaultMaxBodyBytes)
        {
            ArgumentNullException.ThrowIfNull(receiver);
            return endpoints.MapPost(pattern, context => HandleAsync(context, receiver.HandleEventAsync, maxBodyBytes));
        }

        /// <summary>
        ///     Reads the raw body and the signature headers, passes them to <paramref name="handle" />
        ///     (<see cref="DiscordHttpReceiver.HandleInteractionAsync" /> or
        ///     <see cref="DiscordHttpReceiver.HandleEventAsync" />) and writes its answer. For apps that route requests
        ///     themselves. Bodies over <paramref name="maxBodyBytes" /> get 413.
        /// </summary>
        public static async Task HandleAsync(HttpContext context,
            Func<string, string, ReadOnlyMemory<byte>, Task<HttpReceiveResult>> handle,
            long maxBodyBytes = DefaultMaxBodyBytes)
        {
            context.Response.Headers.CacheControl = "no-store";
            if (context.Request.ContentLength > maxBodyBytes)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }

            IHttpMaxRequestBodySizeFeature sizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (sizeFeature is { IsReadOnly: false })
            {
                sizeFeature.MaxRequestBodySize = maxBodyBytes;
            }

            using MemoryStream body = new();
            try
            {
                await context.Request.Body.CopyToAsync(body, context.RequestAborted);
            }
            catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }

            // Without a Content-Length (chunked) and without a server limit, the copy above is the only check
            if (body.Length > maxBodyBytes)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }

            HttpReceiveResult result = await handle(
                context.Request.Headers[DiscordHttpReceiver.SignatureHeader].ToString(),
                context.Request.Headers[DiscordHttpReceiver.TimestampHeader].ToString(),
                body.GetBuffer().AsMemory(0, (int)body.Length));

            context.Response.StatusCode = result.StatusCode;
            if (result.Body != null)
            {
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(result.Body);
            }
        }
    }
}
