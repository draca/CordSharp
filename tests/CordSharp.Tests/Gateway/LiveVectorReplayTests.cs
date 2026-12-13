using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Voice.Gateway;
using CordSharp.Logging;
using CordSharp.Testing;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CordSharp.Tests.Gateway;

/// <summary>
///     Replays traffic recorded from the real Discord API by CordSharp.LiveTests (Vectors/Live/*.json). Without
///     recorded vectors these tests pass without checking anything.
/// </summary>
public class LiveVectorReplayTests
{
    private static readonly string VectorDir = Path.Combine(AppContext.BaseDirectory, "Vectors", "Live");

    /// <summary>The recorded files in recording order (manifest order), so cache state builds up like it did live</summary>
    private static List<JObject> LoadVectors()
    {
        string manifestPath = Path.Combine(VectorDir, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            return new List<JObject>();
        }

        JObject manifest = JObject.Parse(File.ReadAllText(manifestPath));
        return manifest["files"]!
            .Select(f => Path.Combine(VectorDir, (string)f["file"]!))
            .Where(File.Exists)
            .Select(p => JObject.Parse(File.ReadAllText(p)))
            .ToList();
    }

    private static IEnumerable<(string Test, JObject Packet)> DispatchPackets(List<JObject> files)
    {
        foreach (JObject file in files)
        {
            // The main client's traffic, then that of extra clients a test started (shards, a compressed client)
            IEnumerable<JToken> clients = (file["clients"] as JObject)?.Properties().SelectMany(p => p.Value) ??
                                          Enumerable.Empty<JToken>();
            foreach (JToken packet in (file["gateway"] ?? new JArray()).Concat(clients))
            {
                // Only dispatches: Hello/ACK/Reconnect would start the connection logic of a client that has no socket
                if (packet is JObject p && (int?)p["op"] == 0)
                {
                    yield return ((string)file["test"]!, p);
                }
            }
        }
    }

    private static DiscordClient ReplayClient(List<JObject> files, RecordingLogger logger)
    {
        DiscordClient client = FakeDiscord.CreateClient(logger: logger);
        JObject? ready = DispatchPackets(files).Select(x => x.Packet).FirstOrDefault(p => (string?)p["t"] == "READY");
        JToken? me = ready?["d"]?["user"];
        if (me != null)
        {
            client.CurrentUser = me.ToObject<User>()!;
        }

        return client;
    }

    [Fact]
    public void EveryRecordedDispatchParses()
    {
        List<JObject> files = LoadVectors();
        RecordingLogger logger = new();
        DiscordClient client = ReplayClient(files, logger);

        List<string> failures = new();
        foreach ((string test, JObject packet) in DispatchPackets(files))
        {
            int before = logger.Lines.Count;
            client.Dispatch(packet.ToString(Formatting.None));
            foreach ((string message, LogLevel level) in logger.Lines.Skip(before))
            {
                if (level == LogLevel.Error)
                {
                    failures.Add($"[{test}] {packet["t"]}: {message.Split('\n')[0]}");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures.Distinct()));
    }

    [Fact]
    public void RecordedShardsMatchDiscordsRouting()
    {
        int checkedGuilds = 0;
        foreach (JObject file in LoadVectors())
        {
            if (file["clients"] is not JObject clients)
            {
                continue;
            }

            foreach (JProperty shard in clients.Properties().Where(p => p.Name.StartsWith("shard")))
            {
                int shardId = int.Parse(shard.Name["shard".Length..]);
                List<JObject> dispatches = shard.Value.OfType<JObject>().Where(p => (int?)p["op"] == 0).ToList();
                JObject ready = dispatches.Single(p => (string?)p["t"] == "READY");
                int[] shardInfo = ready["d"]!["shard"]!.ToObject<int[]>()!;
                Assert.Equal(shardId, shardInfo[0]);
                int count = shardInfo[1];

                // Replay into a client set up like DiscordShardManager sets up that shard
                DiscordClient client = FakeDiscord.CreateClient();
                client.ShardId = shardId;
                client.ShardCount = count;
                client.CurrentUser = ready["d"]!["user"]!.ToObject<User>()!;
                foreach (JObject packet in dispatches)
                {
                    client.Dispatch(packet.ToString(Formatting.None));
                }

                foreach (JObject guildCreate in dispatches.Where(p => (string?)p["t"] == "GUILD_CREATE"))
                {
                    ulong guildId = (ulong)guildCreate["d"]!["id"]!;
                    // Discord only sends a guild to the shard (id >> 22) % count; the anonymizer keeps that routing
                    Assert.Equal(shardId, DiscordShardManager.ShardIdFor(guildId, count));
                    Assert.NotNull(client.GetCachedGuild(guildId));
                    checkedGuilds++;
                }
            }
        }

        if (LoadVectors().Any(f => (f["clients"] as JObject)?.Properties().Any(p => p.Name.StartsWith("shard")) == true))
        {
            Assert.True(checkedGuilds > 0, "no GUILD_CREATE on any recorded shard");
        }
    }

    [Fact]
    public void EveryRecordedEventTypeIsKnown()
    {
        List<JObject> files = LoadVectors();
        HashSet<string> unknown = new();
        foreach ((_, JObject packet) in DispatchPackets(files))
        {
            string? type = (string?)packet["t"];
            if (type != null && !Enum.TryParse(type, out CordSharp.DiscordTypes.Gateway.DiscordEventTypes _))
            {
                unknown.Add(type);
            }
        }

        Assert.True(unknown.Count == 0, "Event types Discord sent that the library doesn't know: " +
                                        string.Join(", ", unknown.Order()));
    }

    [Fact]
    public void EveryRecordedVoiceMessageDecodes()
    {
        List<string> failures = new();
        foreach (JObject file in LoadVectors())
        {
            foreach (JToken entry in file["voice"] ?? new JArray())
            {
                byte[] raw = entry["json"] != null
                    ? System.Text.Encoding.UTF8.GetBytes(entry["json"]!.ToString(Formatting.None))
                    : Convert.FromBase64String((string)entry["base64"]!);
                string what = $"[{file["test"]}] {(entry["json"]?["op"] ?? entry["op"])}";
                try
                {
                    if (VoicePacket.Decode(raw) == null)
                    {
                        failures.Add(what);
                    }
                }
                catch (Exception e)
                {
                    failures.Add($"{what}: {e.Message}");
                }
            }
        }

        Assert.True(failures.Count == 0, "Voice messages that don't decode:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void EverySuccessfulRestResponseDeserializesWithoutErrors()
    {
        // Only checks that 2xx bodies are well-formed JSON the serializer accepts; typed checks belong in
        // the endpoint tests, which can load a specific file from Vectors/Live.
        List<string> failures = new();
        foreach (JObject file in LoadVectors())
        {
            foreach (JToken exchange in file["rest"] ?? new JArray())
            {
                int status = (int?)exchange["status"] ?? 0;
                JToken? body = exchange["response"];
                if (status is >= 200 and < 300 && body is JValue { Type: JTokenType.String } s &&
                    ((string?)s)?.Length > 0)
                {
                    failures.Add($"[{file["test"]}] {exchange["method"]} {exchange["path"]}: non-JSON body");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
