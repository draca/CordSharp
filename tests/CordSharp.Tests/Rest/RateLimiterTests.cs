using System.Net;
using CordSharp.Rest;

namespace CordSharp.Tests.Rest;

public class RateLimiterTests
{
    private DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly List<TimeSpan> waits = new();
    private readonly RestRateLimiter limiter;

    public RateLimiterTests()
    {
        // Sleeping advances the fake clock, so waits end
        limiter = new RestRateLimiter(() => now, (t, _) =>
        {
            waits.Add(t);
            now += t;
            return Task.CompletedTask;
        });
    }

    private static HttpResponseMessage Response(HttpStatusCode status = HttpStatusCode.OK, string bucket = "b1",
        int limit = 5, int remaining = 4, double resetAfter = 1, bool global = false)
    {
        HttpResponseMessage response = new(status);
        response.Headers.TryAddWithoutValidation("X-RateLimit-Bucket", bucket);
        response.Headers.TryAddWithoutValidation("X-RateLimit-Limit", limit.ToString());
        response.Headers.TryAddWithoutValidation("X-RateLimit-Remaining", remaining.ToString());
        response.Headers.TryAddWithoutValidation("X-RateLimit-Reset-After", resetAfter.ToString("0.###",
            System.Globalization.CultureInfo.InvariantCulture));
        if (global)
        {
            response.Headers.TryAddWithoutValidation("X-RateLimit-Global", "true");
        }

        return response;
    }

    [Theory]
    [InlineData("GET", "/channels/123456789/messages/987654321", "GET /channels/:id/messages/:id", "123456789")]
    [InlineData("GET", "/channels/123456789/messages?limit=5", "GET /channels/:id/messages", "123456789")]
    [InlineData("PUT", "/channels/123456789/messages/987654321/reactions/%F0%9F%91%8D/@me",
        "PUT /channels/:id/messages/:id/reactions/:emoji/@me", "123456789")]
    [InlineData("POST", "/webhooks/123456789/secret-token", "POST /webhooks/:id/:token", "123456789/secret-token")]
    [InlineData("PATCH", "/guilds/555555555/members/666666666", "PATCH /guilds/:id/members/:id", "555555555")]
    [InlineData("DELETE", "/channels/123456789/messages/987654321", "DELETE DELETE-MESSAGE", "123456789")]
    [InlineData("GET", "/users/@me", "GET /users/@me", "")]
    public void RouteKeys(string method, string path, string route, string major)
    {
        (string Route, string Major) key = RestRateLimiter.GetRouteKey(new HttpMethod(method), path);

        Assert.Equal(route, key.Route);
        Assert.Equal(major, key.Major);
    }

    [Fact]
    public void InteractionRoutesAreExemptFromTheGlobalLimit()
    {
        Assert.True(RestRateLimiter.IsGlobalExempt("/interactions/1/tok/callback"));
        Assert.True(RestRateLimiter.IsGlobalExempt("/webhooks/123456/tok/messages/@original"));
        Assert.False(RestRateLimiter.IsGlobalExempt("/webhooks/123456"));
        Assert.False(RestRateLimiter.IsGlobalExempt("/channels/1/messages"));
    }

    [Fact]
    public async Task FirstRequestDoesNotWait()
    {
        await limiter.WaitTurnAsync(HttpMethod.Get, "/channels/1/messages");

        Assert.Empty(waits);
    }

    [Fact]
    public async Task EmptyBucketWaitsForReset()
    {
        await limiter.WaitTurnAsync(HttpMethod.Get, "/channels/111111/messages");
        limiter.Update(HttpMethod.Get, "/channels/111111/messages", Response(remaining: 0, resetAfter: 3));

        await limiter.WaitTurnAsync(HttpMethod.Get, "/channels/111111/messages");

        Assert.Equal(TimeSpan.FromSeconds(3), Assert.Single(waits));
    }

    [Fact]
    public async Task RemainingIsReservedSoParallelCallersDontOvershoot()
    {
        limiter.Update(HttpMethod.Get, "/channels/111111/messages", Response(remaining: 2, resetAfter: 5));

        await limiter.WaitTurnAsync(HttpMethod.Get, "/channels/111111/messages");
        await limiter.WaitTurnAsync(HttpMethod.Get, "/channels/111111/messages");
        Assert.Empty(waits);

        await limiter.WaitTurnAsync(HttpMethod.Get, "/channels/111111/messages");
        Assert.Equal(TimeSpan.FromSeconds(5), Assert.Single(waits));
    }

    [Fact]
    public async Task MajorParametersHaveSeparateBuckets()
    {
        limiter.Update(HttpMethod.Get, "/channels/111111/messages", Response(remaining: 0, resetAfter: 3));

        await limiter.WaitTurnAsync(HttpMethod.Get, "/channels/222222/messages");

        Assert.Empty(waits);
    }

    [Fact]
    public async Task RoutesSharingABucketHashShareTheLimit()
    {
        limiter.Update(HttpMethod.Get, "/channels/111111/messages/999999", Response(bucket: "shared", remaining: 0));
        limiter.Update(HttpMethod.Get, "/channels/111111/pins", Response(bucket: "shared", remaining: 0, resetAfter: 2));

        await limiter.WaitTurnAsync(HttpMethod.Get, "/channels/111111/messages/888888");

        Assert.Equal(TimeSpan.FromSeconds(2), Assert.Single(waits));
    }

    [Fact]
    public async Task GlobalLimitPerSecond()
    {
        limiter.GlobalPerSecond = 3;
        for (int i = 0; i < 3; i++)
        {
            await limiter.WaitTurnAsync(HttpMethod.Get, $"/channels/{100000 + i}/messages");
        }

        Assert.Empty(waits);

        await limiter.WaitTurnAsync(HttpMethod.Get, "/channels/200000/messages");
        Assert.Equal(TimeSpan.FromSeconds(1), Assert.Single(waits));
    }

    [Fact]
    public async Task Global429BlocksEveryRoute()
    {
        limiter.Update(HttpMethod.Post, "/channels/111111/messages",
            Response(HttpStatusCode.TooManyRequests, global: true), TimeSpan.FromSeconds(4));

        await limiter.WaitTurnAsync(HttpMethod.Get, "/guilds/333333/roles");

        Assert.Equal(TimeSpan.FromSeconds(4), Assert.Single(waits));
    }

    [Fact]
    public async Task Route429BlocksOnlyThatBucket()
    {
        limiter.Update(HttpMethod.Post, "/channels/111111/messages",
            Response(HttpStatusCode.TooManyRequests, remaining: 0, resetAfter: 0.5), TimeSpan.FromSeconds(4));

        await limiter.WaitTurnAsync(HttpMethod.Get, "/guilds/333333/roles");
        Assert.Empty(waits);

        await limiter.WaitTurnAsync(HttpMethod.Post, "/channels/111111/messages");
        Assert.Equal(TimeSpan.FromSeconds(4), Assert.Single(waits));
    }

    [Fact]
    public async Task AsyncWaitUsesTheDelay()
    {
        List<TimeSpan> delays = new();
        RestRateLimiter asyncLimiter = new(() => now, delay: (t, _) =>
        {
            delays.Add(t);
            now += t;
            return Task.CompletedTask;
        });
        asyncLimiter.Update(HttpMethod.Get, "/channels/111111/messages", Response(remaining: 0, resetAfter: 2));

        await asyncLimiter.WaitTurnAsync(HttpMethod.Get, "/channels/111111/messages");

        Assert.Equal(TimeSpan.FromSeconds(2), Assert.Single(delays));
    }
}
