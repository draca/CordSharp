using System.Reflection;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Testing;

namespace CordSharp.Tests.Http;

public class RestCancellationTests
{
    [Fact]
    public void EveryAsyncRestMethodTakesACancellationToken()
    {
        List<string> missing = typeof(DiscordRest).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => typeof(Task).IsAssignableFrom(m.ReturnType))
            .Where(m => m.GetParameters().All(p => p.ParameterType != typeof(CancellationToken)))
            .Select(m => m.Name).ToList();

        Assert.True(missing.Count == 0, "Without a CancellationToken: " + string.Join(", ", missing));
    }

    [Fact]
    public async Task ACancelledTokenStopsTheRequest()
    {
        FakeDiscordHandler http = new();
        DiscordClient client = FakeDiscord.CreateClient(http);
        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.discordRest.GetUserAsync(5, cts.Token));
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task OverloadsPassTheTokenOn()
    {
        FakeDiscordHandler http = new();
        DiscordClient client = FakeDiscord.CreateClient(http);
        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.discordRest.DeleteMessageAsync(new Message { id = 1, channel_id = 2 }, ct: cts.Token));
        Assert.Empty(http.Requests);
    }
}
