using System.Buffers.Binary;
using System.Security.Cryptography;
using CordSharp.Voice.Dave.Mls;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace CordSharp.LiveTests.Framework;

/// <summary>
///     Replaces the live identities in recorded vectors with stable fakes: user ids, usernames and display names,
///     guild ids and names, avatar/banner hashes and server tags. The fakes are an HMAC of the real value with a
///     random salt kept in vectors.salt (gitignored), so they stay the same across runs (a re-recorded test matches
///     the rest of the set) but can't be traced back. Channel, message and role ids are left alone; the @everyone
///     role shares the guild id and is mapped with it.
/// </summary>
public sealed class VectorAnonymizer
{
    public const string SaltFileName = "vectors.salt";

    /// <summary>
    ///     The real identities found so far (gitignored, like the salt). A filtered run only sees part of the guild,
    ///     e.g. a bot's managed role without the bot's user object; with this file it still replaces what earlier
    ///     runs found.
    /// </summary>
    public const string KnownFileName = "vectors.known";

    private static readonly string[] NameKeys = { "username", "global_name", "display_name" };
    private static readonly string[] HashKeys = { "avatar", "banner" };

    private readonly byte[] salt;
    private readonly HashSet<string> userIds = new();
    private readonly HashSet<string> guildIds = new();
    private readonly HashSet<string> names = new(StringComparer.Ordinal);
    private readonly HashSet<string> guildNames = new(StringComparer.Ordinal);
    private string knownPath;
    private Dictionary<string, string> idMap;
    private Regex idPattern;

    public VectorAnonymizer(byte[] salt)
    {
        this.salt = salt;
    }

    /// <summary>The salt next to the project (created on first use)</summary>
    public static VectorAnonymizer Load()
    {
        string dir = ProjectDirectory();
        string path = Path.Combine(dir, SaltFileName);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
        }

        VectorAnonymizer anonymizer = new(Convert.FromHexString(File.ReadAllText(path).Trim()))
        {
            knownPath = Path.Combine(dir, KnownFileName)
        };
        if (File.Exists(anonymizer.knownPath))
        {
            JObject known = JObject.Parse(File.ReadAllText(anonymizer.knownPath));
            void Fill(HashSet<string> set, string key) => set.UnionWith(known[key]?.Values<string>() ?? []);
            Fill(anonymizer.userIds, "user_ids");
            Fill(anonymizer.guildIds, "guild_ids");
            Fill(anonymizer.names, "names");
            Fill(anonymizer.guildNames, "guild_names");
        }

        return anonymizer;
    }

    /// <summary>Writes the identities found so far to <see cref="KnownFileName" />, when loaded with <see cref="Load" /></summary>
    public void SaveKnown()
    {
        if (knownPath == null)
        {
            return;
        }

        File.WriteAllText(knownPath, new JObject
        {
            ["user_ids"] = new JArray(userIds.Order()),
            ["guild_ids"] = new JArray(guildIds.Order()),
            ["names"] = new JArray(names.Order()),
            ["guild_names"] = new JArray(guildNames.Order())
        }.ToString());
    }

    private static string ProjectDirectory()
    {
        for (DirectoryInfo d = new(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "CordSharp.LiveTests.csproj")))
            {
                return d.FullName;
            }
        }

        return Directory.GetCurrentDirectory();
    }

    public void AddUserId(ulong id)
    {
        if (id != 0)
        {
            userIds.Add(id.ToString());
        }
    }

    public void AddGuildId(ulong id)
    {
        if (id != 0)
        {
            guildIds.Add(id.ToString());
        }
    }

    /// <summary>First pass: find every user and guild in the documents</summary>
    public void Collect(JToken token)
    {
        idMap = null;
        switch (token)
        {
            case JObject o:
                if (o["username"] is JValue && o["id"] is JValue userId)
                {
                    userIds.Add((string)userId);
                    foreach (string key in NameKeys)
                    {
                        if (o[key] is JValue { Type: JTokenType.String } n && !string.IsNullOrEmpty((string)n))
                        {
                            names.Add((string)n);
                        }
                    }
                }

                // Guild objects: GUILD_CREATE/UPDATE, GET /guilds/{id}, /users/@me/guilds
                if (o["id"] is JValue guildId && o["name"] is JValue guildName &&
                    (o["owner_id"] != null || o["features"] != null || o["roles"] != null && o["channels"] != null))
                {
                    guildIds.Add((string)guildId);
                    names.Add((string)guildName);
                    guildNames.Add((string)guildName);
                }

                // A bot's managed role: tags.bot_id is the bot's user id, the role is named after the bot
                if (o["tags"] is JObject { } tags && tags["bot_id"] is JValue { Type: JTokenType.String } botId)
                {
                    userIds.Add((string)botId);
                    if (o["managed"] is JValue { Type: JTokenType.Boolean } m && (bool)m &&
                        o["name"] is JValue { Type: JTokenType.String } roleName)
                    {
                        names.Add((string)roleName);
                    }
                }

                foreach (string key in new[] { "guild_id", "identity_guild_id" })
                {
                    if (o[key] is JValue { Type: JTokenType.String } g)
                    {
                        guildIds.Add((string)g);
                    }
                }

                foreach (JProperty p in o.Properties())
                {
                    Collect(p.Value);
                }

                break;
            case JArray a:
                foreach (JToken t in a)
                {
                    Collect(t);
                }

                break;
        }
    }

    /// <summary>The fake for a real user or guild id (the same real id always gives the same fake)</summary>
    public string FakeId(string realId)
    {
        byte[] h = Hmac("id:" + realId);
        // A snowflake-sized number (18-19 digits) that is clearly not the original
        ulong value = BitConverter.ToUInt64(h, 0) % 8_000_000_000_000_000_000UL + 1_000_000_000_000_000_000UL;
        if (ulong.TryParse(realId, out ulong real))
        {
            // Keep shard routing, (id >> 22) % shard_count, for every shard count up to 16: 720720 = lcm(1..16)
            const ulong routing = 720720;
            ulong timestamp = value >> 22;
            timestamp = timestamp - timestamp % routing + (real >> 22) % routing;
            value = (timestamp << 22) | (value & 0x3FFFFF);
        }

        return value.ToString();
    }

    private string FakeName(string real)
    {
        return "user_" + Convert.ToHexString(Hmac("name:" + real))[..8].ToLowerInvariant();
    }

    private string FakeGuildName(string real)
    {
        return "Test Guild " + Convert.ToHexString(Hmac("guild:" + real))[..4];
    }

    private string FakeHash(string real)
    {
        string hex = Convert.ToHexString(Hmac("hash:" + real))[..32].ToLowerInvariant();
        return real.StartsWith("a_") ? "a_" + hex : hex;
    }

    private byte[] Hmac(string value)
    {
        return HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(value));
    }

    private void Prepare()
    {
        if (idMap != null)
        {
            return;
        }

        idMap = userIds.Concat(guildIds).Distinct().ToDictionary(id => id, FakeId);
        // Ids inside longer strings: mentions <@id>, URLs, REST paths. Digit boundaries so a longer number that
        // merely contains an id isn't touched.
        idPattern = idMap.Count == 0
            ? null
            : new Regex(@"(?<!\d)(" + string.Join("|", idMap.Keys.OrderByDescending(k => k.Length)) + @")(?!\d)",
                RegexOptions.Compiled);
    }

    /// <summary>Second pass: rewrite in place</summary>
    public void Rewrite(JToken token)
    {
        Prepare();
        switch (token)
        {
            case JObject o:
                bool isUser = o["username"] is JValue && o["id"] is JValue;
                bool isGuild = o["id"] is JValue gid && guildIds.Contains((string)gid) && o["name"] is JValue;
                foreach (JProperty p in o.Properties().ToList())
                {
                    if (p.Value is JValue { Type: JTokenType.String } v)
                    {
                        string s = (string)v;
                        if (isUser && NameKeys.Contains(p.Name) && !string.IsNullOrEmpty(s))
                        {
                            p.Value = FakeName(s);
                        }
                        else if (isUser && HashKeys.Contains(p.Name) && !string.IsNullOrEmpty(s))
                        {
                            p.Value = FakeHash(s);
                        }
                        else if (isGuild && p.Name is "name")
                        {
                            p.Value = FakeGuildName(s);
                        }
                        else if (p.Name is "tag" && o["identity_guild_id"] != null)
                        {
                            p.Value = "TAG" + Convert.ToHexString(Hmac("tag:" + s))[..1];
                        }
                        else if (p.Name is "badge" && o["identity_guild_id"] != null)
                        {
                            p.Value = FakeHash(s);
                        }
                        else
                        {
                            p.Value = RewriteString(s);
                        }
                    }
                    else
                    {
                        Rewrite(p.Value);
                    }
                }

                break;
            case JArray a:
                for (int i = 0; i < a.Count; i++)
                {
                    if (a[i] is JValue { Type: JTokenType.String } v)
                    {
                        a[i] = RewriteString((string)v);
                    }
                    else
                    {
                        Rewrite(a[i]);
                    }
                }

                break;
        }
    }

    private string RewriteString(string s)
    {
        if (string.IsNullOrEmpty(s))
        {
            return s;
        }

        if (idPattern != null)
        {
            s = idPattern.Replace(s, m => idMap[m.Value]);
        }

        // Names inside free text (message content, audit log changes, embeds). Longest first so a guild name that
        // contains a username is replaced as a whole; short names only when they are the entire string.
        foreach (string name in names.OrderByDescending(n => n.Length))
        {
            if (s == name)
            {
                return FakeFor(name);
            }

            if (name.Length >= 6 && s.Contains(name, StringComparison.Ordinal))
            {
                s = s.Replace(name, FakeFor(name), StringComparison.Ordinal);
            }
        }

        return s;
    }

    private string FakeFor(string name)
    {
        return guildNames.Contains(name) ? FakeGuildName(name) : FakeName(name);
    }

    /// <summary>
    ///     Rewrites user ids inside the binary DAVE messages of one vector file. Plain messages (op 27 proposals and
    ///     the rest) get the 8-byte big-endian ids swapped in place. The op 30 Welcome carries the ids encrypted: its
    ///     GroupInfo is decrypted with the file's recorded join keys, rewritten and encrypted again, so it still
    ///     decrypts with those keys. Signatures by other clients and by Discord, the tree hash and the KeyPackageRef
    ///     no longer match afterwards; these messages are for parsing and decryption tests, not for verification.
    ///     Returns how many messages changed.
    /// </summary>
    public int RewriteVoiceBinary(JObject file)
    {
        Prepare();
        List<(byte[] real, byte[] fake)> ids = userIds.Where(id => ulong.TryParse(id, out _))
            .Select(id => (BigEndian(ulong.Parse(id)), BigEndian(ulong.Parse(idMap[id]))))
            .ToList();
        List<HpkePrivateKey> joinKeys = (file["dave_keys"] as JArray ?? new JArray())
            .Where(k => (string)k["label"] == "join_init_private")
            .Select(k => HpkePrivateKey.FromScalar(Convert.FromHexString((string)k["hex"]!)))
            .ToList();

        int changed = 0;
        foreach (JToken entry in file["voice"] as JArray ?? new JArray())
        {
            if (entry["base64"] is not JValue b64)
            {
                continue;
            }

            byte[] raw = Convert.FromBase64String((string)b64!);
            byte[] rewritten = (int?)entry["op"] == 30 ? RewriteWelcome(raw, ids, joinKeys) : ReplaceIds(raw, ids);
            if (!rewritten.AsSpan().SequenceEqual(raw))
            {
                entry["base64"] = Convert.ToBase64String(rewritten);
                changed++;
            }
        }

        return changed;
    }

    private static byte[] RewriteWelcome(byte[] raw, List<(byte[] real, byte[] fake)> ids, List<HpkePrivateKey> joinKeys)
    {
        // uint16 sequence, uint8 opcode, uint16 transition id, then the MLS Welcome
        const int header = 5;
        Welcome welcome = Welcome.Read(new TlsReader(raw[header..]));
        foreach (HpkePrivateKey key in joinKeys)
        {
            for (int i = 0; i < welcome.Secrets.Count; i++)
            {
                GroupSecrets secrets;
                try
                {
                    secrets = welcome.DecryptSecrets(i, key);
                }
                catch (Exception)
                {
                    continue; // another member's secrets, or another session's key
                }

                (byte[] aeadKey, byte[] nonce) = GroupInfoKeyNonce(secrets.JoinerSecret);
                byte[] groupInfo = Suite.AeadOpen(aeadKey, nonce, [], welcome.EncryptedGroupInfo)
                                   ?? throw new InvalidOperationException("Welcome GroupInfo did not decrypt");
                byte[] encryptedGroupInfo = Suite.AeadSeal(aeadKey, nonce, [], ReplaceIds(groupInfo, ids));

                // The secrets are bound to the encrypted GroupInfo, so ours are sealed again to the same init key.
                // Other members' entries can't be re-sealed and are left as they were.
                List<EncryptedGroupSecrets> newSecrets = welcome.Secrets.ToList();
                newSecrets[i] = new EncryptedGroupSecrets
                {
                    NewMember = welcome.Secrets[i].NewMember,
                    EncryptedSecrets = Suite.EncryptWithLabel(key.PublicKey, EncryptLabel.Welcome, encryptedGroupInfo,
                        TlsWriter.Marshal(secrets.Write))
                };
                Welcome result = new()
                {
                    CipherSuite = welcome.CipherSuite,
                    Secrets = newSecrets,
                    EncryptedGroupInfo = encryptedGroupInfo
                };
                return raw[..header].Concat(TlsWriter.Marshal(result.Write)).ToArray();
            }
        }

        // Not addressed to any recorded key: nothing readable to rewrite except plaintext
        return ReplaceIds(raw, ids);
    }

    /// <summary>Same derivation as Welcome.GroupInfoKeyNonce (RFC 9420 §8, no PSKs)</summary>
    private static (byte[] key, byte[] nonce) GroupInfoKeyNonce(byte[] joinerSecret)
    {
        byte[] welcomeSecret = Suite.DeriveSecret(Suite.Extract(joinerSecret, Suite.Zero), "welcome");
        return (Suite.ExpandWithLabel(welcomeSecret, "key", [], Suite.KeySize),
            Suite.ExpandWithLabel(welcomeSecret, "nonce", [], Suite.NonceSize));
    }

    private static byte[] ReplaceIds(byte[] data, List<(byte[] real, byte[] fake)> ids)
    {
        byte[] result = (byte[])data.Clone();
        foreach ((byte[] real, byte[] fake) in ids)
        {
            int position = 0;
            while (position <= result.Length - real.Length)
            {
                int relative = result.AsSpan(position).IndexOf(real);
                if (relative < 0)
                {
                    break;
                }

                fake.CopyTo(result, position + relative);
                position += relative + real.Length;
            }
        }

        return result;
    }

    private static byte[] BigEndian(ulong value)
    {
        byte[] b = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(b, value);
        return b;
    }

    /// <summary>The real user ids found, for rewriting binary voice data</summary>
    public IReadOnlyDictionary<ulong, ulong> UserIdMap()
    {
        return userIds.Where(id => ulong.TryParse(id, out _))
            .ToDictionary(ulong.Parse, id => ulong.Parse(FakeId(id)));
    }
}
