using System.Net;
using System.Text;
using CordSharp;
using CordSharp.AspNetCore;
using CordSharp.Testing;
using CordSharp.Voice.LibSodium;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace CordSharp.Tests.Http;

/// <summary>The ASP.NET Core endpoints in front of <see cref="DiscordHttpReceiver" /></summary>
public class DiscordEndpointsTests
{
    private readonly FakeDiscordHandler http = new();
    private readonly DiscordHttpReceiver receiver;
    private readonly byte[] secretKey;

    public DiscordEndpointsTests()
    {
        byte[] publicKey;
        (publicKey, secretKey) = Sodium_sign.CreateKeyPair();
        http.RespondTo("/applications/@me", HttpStatusCode.OK,
            $$"""{"id":"1000","name":"bot","verify_key":"{{Convert.ToHexString(publicKey)}}"}""");
        DiscordRest rest = new("MTAwMA.x.y", null, http) { Delay = (_, _) => Task.CompletedTask };
        receiver = new DiscordHttpReceiver(rest, _ => Task.CompletedTask);
    }

    private DefaultHttpContext Request(string json, bool sign = true, long? contentLength = null)
    {
        byte[] body = Encoding.UTF8.GetBytes(json);
        DefaultHttpContext context = new();
        context.Request.Method = "POST";
        context.Request.Body = new MemoryStream(body);
        context.Request.ContentLength = contentLength ?? body.Length;
        context.Response.Body = new MemoryStream();
        if (sign)
        {
            string timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            context.Request.Headers[DiscordHttpReceiver.TimestampHeader] = timestamp;
            context.Request.Headers[DiscordHttpReceiver.SignatureHeader] = Convert.ToHexString(
                Sodium_sign.Sign(Encoding.UTF8.GetBytes(timestamp).Concat(body).ToArray(), secretKey));
        }

        return context;
    }

    private static string ResponseBody(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return new StreamReader(context.Response.Body).ReadToEnd();
    }

    [Fact]
    public async Task SignedPingGetsPong()
    {
        DefaultHttpContext context = Request("""{"id":"5","type":1,"token":"t","version":1}""");

        await DiscordEndpoints.HandleAsync(context, receiver.HandleInteractionAsync);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("application/json", context.Response.ContentType);
        Assert.Equal("""{"type":1}""", ResponseBody(context));
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task UnsignedRequestGets401()
    {
        DefaultHttpContext context = Request("""{"id":"5","type":1}""", sign: false);

        await DiscordEndpoints.HandleAsync(context, receiver.HandleInteractionAsync);

        Assert.Equal(401, context.Response.StatusCode);
        Assert.Equal("", ResponseBody(context));
    }

    [Fact]
    public async Task EventPingGets204()
    {
        DefaultHttpContext context = Request("""{"version":1,"application_id":"1000","type":0}""");

        await DiscordEndpoints.HandleAsync(context, receiver.HandleEventAsync);

        Assert.Equal(204, context.Response.StatusCode);
    }

    [Fact]
    public async Task DeclaredBodyOverTheLimitGets413WithoutReading()
    {
        DefaultHttpContext context = Request("{}", contentLength: 2_000_000);

        await DiscordEndpoints.HandleAsync(context, receiver.HandleInteractionAsync);

        Assert.Equal(413, context.Response.StatusCode);
        Assert.Equal(0, context.Request.Body.Position);
    }

    [Fact]
    public async Task BodyOverTheLimitWithoutLengthGets413()
    {
        DefaultHttpContext context = Request(new string('x', 200));
        context.Request.ContentLength = null;

        await DiscordEndpoints.HandleAsync(context, receiver.HandleInteractionAsync, maxBodyBytes: 100);

        Assert.Equal(413, context.Response.StatusCode);
    }

    [Fact]
    public void MapAddsPostEndpoints()
    {
        WebApplication app = WebApplication.CreateSlimBuilder().Build();

        app.MapDiscordInteractions("/discord/interactions", receiver);
        app.MapDiscordEvents("/discord/events", receiver);

        List<RouteEndpoint> endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().ToList();
        Assert.Equal(["/discord/interactions", "/discord/events"], endpoints.Select(e => e.RoutePattern.RawText));
        Assert.All(endpoints, e => Assert.Equal(["POST"],
            e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods));
    }
}
