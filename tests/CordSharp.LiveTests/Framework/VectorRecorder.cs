using CordSharp;
using CordSharp.Voice;
using CordSharp.Voice.Dave;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CordSharp.LiveTests.Framework;

/// <summary>
///     Records the raw traffic of a live run as test vectors for CordSharp.Tests: REST requests and responses, gateway
///     packets, voice gateway messages (including binary DAVE/MLS opcodes), raw voice UDP packets and the bot's own
///     throwaway DAVE keys. One file per test, written when the run ends. Anything recorded before the first test
///     goes to _setup.json, after the last one to _cleanup.json. Events that arrive after a test ended stay in that
///     test's file. A partial run (--filter) merges into the existing set instead of replacing it.
/// </summary>
public sealed class VectorRecorder
{
    /// <summary>Raw UDP packets kept per test. Enough for a few seconds of one speaker.</summary>
    private const int MaxUdpPerBucket = 300;

    private sealed class Bucket
    {
        public string Name;
        public string Outcome;
        public string Message;
        public readonly JArray Rest = new();
        public readonly JArray Gateway = new();
        public readonly JArray Voice = new();
        public readonly JArray Udp = new();
        public readonly JArray DaveKeys = new();

        /// <summary>Gateway traffic of extra clients a test starts itself (shards, a compressed client), per label</summary>
        public readonly JObject Clients = new();

        public int ClientCount => Clients.Properties().Sum(p => ((JArray)p.Value).Count);
    }

    private readonly object gate = new();
    private readonly List<Bucket> buckets = new();
    private readonly string token;
    private readonly VectorAnonymizer anonymizer;
    private Bucket current;

    public VectorRecorder(string directory, string token, VectorAnonymizer anonymizer)
    {
        Directory = directory;
        this.token = token;
        this.anonymizer = anonymizer;
        current = new Bucket { Name = "_setup" };
        buckets.Add(current);
    }

    public string Directory { get; }

    public static string DefaultDirectory()
    {
        DirectoryInfo dir = new(System.IO.Directory.GetCurrentDirectory());
        for (DirectoryInfo d = dir; d != null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "CordSharp.slnx")))
            {
                return Path.Combine(d.FullName, "tests", "CordSharp.Tests", "Vectors", "Live");
            }
        }

        for (DirectoryInfo d = new(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "CordSharp.slnx")))
            {
                return Path.Combine(d.FullName, "tests", "CordSharp.Tests", "Vectors", "Live");
            }
        }

        return Path.Combine(System.IO.Directory.GetCurrentDirectory(), "vectors");
    }

    /// <summary>Hooks the client's raw traffic and DAVE key generation</summary>
    public void Attach(DiscordClient client)
    {
        client.RawGatewayReceived += OnGateway;
        VoiceNative.RawVoiceObserver = OnVoice;
        VoiceNative.RawVoiceUdpObserver = OnUdp;
        DaveSession.KeyObserver = OnDaveKey;
    }

    /// <summary>
    ///     Hooks the gateway of a client a test creates itself. Its traffic goes to the current test's file under
    ///     <c>clients.&lt;label&gt;</c>, apart from the main client's <c>gateway</c>.
    /// </summary>
    public void AttachExtra(DiscordClient client, string label)
    {
        client.RawGatewayReceived += raw => Add(b =>
        {
            if (b.Clients[label] is not JArray list)
            {
                b.Clients[label] = list = new JArray();
            }

            return list;
        }, Parse(raw));
    }

    public HttpMessageHandler CreateHttpHandler()
    {
        return new RecordingHttpHandler(this) { InnerHandler = new HttpClientHandler() };
    }

    public void Begin(string testId)
    {
        lock (gate)
        {
            current = new Bucket { Name = testId };
            buckets.Add(current);
        }
    }

    /// <summary>Marks the test's result; late events keep going into its bucket until the next Begin</summary>
    public void End(Outcome outcome, string message)
    {
        lock (gate)
        {
            current.Outcome = outcome.ToString();
            current.Message = message;
        }
    }

    /// <summary>All tests ran; what follows (cleanup) goes to _cleanup</summary>
    public void Finish()
    {
        lock (gate)
        {
            current = new Bucket { Name = "_cleanup" };
            buckets.Add(current);
        }
    }

    private void Add(Func<Bucket, JArray> list, JToken item)
    {
        lock (gate)
        {
            list(current).Add(item);
        }
    }

    private void OnGateway(string raw)
    {
        Add(b => b.Gateway, Parse(raw));
    }

    private static JToken Parse(string raw)
    {
        try
        {
            return JToken.Parse(raw);
        }
        catch (JsonException)
        {
            return raw;
        }
    }

    private void OnVoice(ulong guildId, byte[] raw)
    {
        JObject entry = new() { ["guild_id"] = guildId.ToString() };
        if (raw.Length > 0 && raw[0] == (byte)'{')
        {
            try
            {
                entry["json"] = JToken.Parse(System.Text.Encoding.UTF8.GetString(raw));
            }
            catch (JsonException)
            {
                entry["base64"] = Convert.ToBase64String(raw);
            }
        }
        else
        {
            // Binary voice opcodes: uint16 sequence, uint8 opcode, payload
            entry["op"] = raw.Length > 2 ? raw[2] : -1;
            entry["base64"] = Convert.ToBase64String(raw);
        }

        Add(b => b.Voice, entry);
    }

    private void OnUdp(ulong guildId, byte[] packet)
    {
        lock (gate)
        {
            if (current.Udp.Count < MaxUdpPerBucket)
            {
                current.Udp.Add(Convert.ToBase64String(packet));
            }
        }
    }

    private void OnDaveKey(string label, byte[] key)
    {
        Add(b => b.DaveKeys, new JObject { ["label"] = label, ["hex"] = Convert.ToHexString(key) });
    }

    internal void AddRest(JObject exchange)
    {
        Add(b => b.Rest, exchange);
    }

    /// <summary>
    ///     Writes every bucket that recorded something, plus manifest.json. With <paramref name="replaceAll" /> the
    ///     directory is rewritten from scratch (a full run). Otherwise the run is merged in: files of the tests that ran
    ///     are replaced in place, everything else (other tests, _setup, _cleanup) is kept.
    /// </summary>
    public void Flush(bool replaceAll)
    {
        List<Bucket> snapshot;
        lock (gate)
        {
            snapshot = buckets.Where(b =>
                b.Rest.Count + b.Gateway.Count + b.Voice.Count + b.Udp.Count + b.DaveKeys.Count + b.ClientCount > 0).ToList();
        }

        System.IO.Directory.CreateDirectory(Directory);
        string manifestPath = Path.Combine(Directory, "manifest.json");

        // Find every user and guild across the whole run first, so an id that only shows up as a bare id in one
        // file (a mention, a REST path) is still replaced
        foreach (Bucket b in snapshot)
        {
            foreach (JToken part in new JToken[] { b.Rest, b.Gateway, b.Voice, b.Clients })
            {
                anonymizer.Collect(part);
            }
        }

        anonymizer.SaveKnown();

        // file name -> manifest entry, in recording order
        List<JObject> entries = new();
        if (!replaceAll && File.Exists(manifestPath))
        {
            entries = JObject.Parse(File.ReadAllText(manifestPath))["files"]!.Cast<JObject>().ToList();
        }
        else
        {
            foreach (string old in System.IO.Directory.GetFiles(Directory, "*.json"))
            {
                File.Delete(old);
            }
        }

        foreach (Bucket b in snapshot)
        {
            string file = b.Name + ".json";
            int existing = entries.FindIndex(e => (string)e["file"] == file);
            bool housekeeping = b.Name.StartsWith('_');
            if (existing >= 0 && housekeeping)
            {
                // A partial run's setup/cleanup traffic adds nothing the full run didn't record
                continue;
            }

            JObject data = new()
            {
                ["test"] = b.Name,
                ["outcome"] = b.Outcome,
                ["message"] = b.Message,
                ["api_version"] = DiscordConstants.ApiVersion,
                ["recorded_at"] = DateTime.UtcNow.ToString("O"),
                ["rest"] = b.Rest,
                ["gateway"] = b.Gateway,
                ["voice"] = b.Voice,
                ["voice_udp"] = b.Udp,
                ["dave_keys"] = b.DaveKeys
            };
            if (b.ClientCount > 0)
            {
                data["clients"] = b.Clients;
            }

            anonymizer.RewriteVoiceBinary(data);
            anonymizer.Rewrite(data);
            File.WriteAllText(Path.Combine(Directory, file), Scrub(data.ToString(Formatting.Indented)));

            JObject entry = new()
            {
                ["file"] = file,
                ["test"] = b.Name,
                ["outcome"] = b.Outcome,
                ["rest"] = b.Rest.Count,
                ["gateway"] = b.Gateway.Count,
                ["voice"] = b.Voice.Count,
                ["voice_udp"] = b.Udp.Count
            };
            if (b.ClientCount > 0)
            {
                entry["clients"] = new JObject(b.Clients.Properties()
                    .Select(p => new JProperty(p.Name, ((JArray)p.Value).Count)));
            }

            if (existing >= 0)
            {
                entries[existing] = entry;
            }
            else
            {
                entries.Add(entry);
            }
        }

        File.WriteAllText(manifestPath, Scrub(new JObject
        {
            ["recorded_at"] = DateTime.UtcNow.ToString("O"),
            ["api_version"] = DiscordConstants.ApiVersion,
            ["anonymized"] = true,
            ["files"] = new JArray(entries)
        }.ToString(Formatting.Indented)));
    }

    /// <summary>
    ///     Anonymizes a vector set recorded before the anonymizer existed, in place. Refuses a set whose manifest
    ///     says it is already anonymized: running twice would remap the fakes again.
    /// </summary>
    public static bool AnonymizeExisting(string directory, VectorAnonymizer anonymizer)
    {
        string manifestPath = Path.Combine(directory, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            Console.Error.WriteLine($"No vector set in {directory}");
            return false;
        }

        JObject manifest = JObject.Parse(File.ReadAllText(manifestPath));
        if ((bool?)manifest["anonymized"] == true)
        {
            Console.WriteLine("Vectors are already anonymized, nothing to do.");
            return true;
        }

        Dictionary<string, JObject> files = System.IO.Directory.GetFiles(directory, "*.json")
            .Where(f => Path.GetFileName(f) != "manifest.json")
            .ToDictionary(f => f, f => JObject.Parse(File.ReadAllText(f)));
        foreach (JObject file in files.Values)
        {
            anonymizer.Collect(file);
        }

        anonymizer.SaveKnown();

        int binary = 0;
        foreach ((string path, JObject file) in files)
        {
            binary += anonymizer.RewriteVoiceBinary(file);
            anonymizer.Rewrite(file);
            File.WriteAllText(path, file.ToString(Formatting.Indented));
        }

        manifest["anonymized"] = true;
        File.WriteAllText(manifestPath, manifest.ToString(Formatting.Indented));
        Console.WriteLine($"Anonymized {files.Count} vector file(s) in {directory} ({binary} binary DAVE message(s))");
        return true;
    }

    /// <summary>The bot token is never in received data, but make sure it can't end up in the repo</summary>
    private string Scrub(string text)
    {
        return string.IsNullOrEmpty(token) ? text : text.Replace(token, "<BOT_TOKEN>");
    }

    private sealed class RecordingHttpHandler : DelegatingHandler
    {
        private static readonly string[] KeptHeaders =
        {
            "X-RateLimit-Limit", "X-RateLimit-Remaining", "X-RateLimit-Reset", "X-RateLimit-Reset-After",
            "X-RateLimit-Bucket", "X-RateLimit-Scope", "X-RateLimit-Global", "Retry-After"
        };

        private readonly VectorRecorder recorder;

        public RecordingHttpHandler(VectorRecorder recorder)
        {
            this.recorder = recorder;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            JObject exchange = new()
            {
                ["method"] = request.Method.Method,
                ["path"] = StripApiPrefix(request.RequestUri?.AbsolutePath),
                ["query"] = request.RequestUri?.Query,
                ["audit_log_reason"] = request.Headers.TryGetValues("X-Audit-Log-Reason", out var r)
                    ? Uri.UnescapeDataString(r.First())
                    : null
            };
            exchange["request"] = await DescribeContentAsync(request.Content);

            HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
            if (response.Content != null)
            {
                // Buffer so the library can still read the body
                await response.Content.LoadIntoBufferAsync(cancellationToken);
            }

            JObject headers = new();
            foreach (string h in KeptHeaders)
            {
                if (response.Headers.TryGetValues(h, out var values))
                {
                    headers[h] = values.First();
                }
            }

            string body = response.Content != null ? await response.Content.ReadAsStringAsync(cancellationToken) : null;
            exchange["status"] = (int)response.StatusCode;
            exchange["response_headers"] = headers;
            exchange["response"] = ParseOrString(body);
            recorder.AddRest(exchange);
            return response;
        }

        private static string StripApiPrefix(string path)
        {
            if (path == null)
            {
                return null;
            }

            int i = path.IndexOf("/api/v", StringComparison.Ordinal);
            if (i < 0)
            {
                return path;
            }

            int slash = path.IndexOf('/', i + 6);
            return slash < 0 ? path : path[slash..];
        }

        private static async Task<JToken> DescribeContentAsync(HttpContent content)
        {
            if (content == null)
            {
                return null;
            }

            if (content is MultipartFormDataContent multipart)
            {
                JArray parts = new();
                foreach (HttpContent part in multipart)
                {
                    string name = part.Headers.ContentDisposition?.Name?.Trim('"');
                    string fileName = part.Headers.ContentDisposition?.FileName?.Trim('"');
                    byte[] bytes = await part.ReadAsByteArrayAsync();
                    JObject p = new() { ["name"] = name, ["filename"] = fileName, ["length"] = bytes.Length };
                    if (fileName == null)
                    {
                        p["body"] = ParseOrString(System.Text.Encoding.UTF8.GetString(bytes));
                    }

                    parts.Add(p);
                }

                return new JObject { ["multipart"] = parts };
            }

            return ParseOrString(await content.ReadAsStringAsync());
        }

        private static JToken ParseOrString(string body)
        {
            if (string.IsNullOrEmpty(body))
            {
                return body;
            }

            try
            {
                return JToken.Parse(body);
            }
            catch (JsonException)
            {
                return body;
            }
        }
    }
}
