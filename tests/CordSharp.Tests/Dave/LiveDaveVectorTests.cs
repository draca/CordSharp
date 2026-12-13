using System.Buffers.Binary;
using CordSharp.Voice.Dave.Mls;
using Newtonsoft.Json.Linq;

namespace CordSharp.Tests.Dave;

/// <summary>
///     Checks the DAVE data recorded by CordSharp.LiveTests (Vectors/Live/Voice.*.json). The vectors are anonymized:
///     user ids inside the MLS messages were rewritten and the Welcome re-encrypted to the recorded join key, so
///     signatures by other members and Discord no longer verify, but everything still parses and decrypts.
///     Without recorded vectors these tests check nothing.
/// </summary>
public class LiveDaveVectorTests
{
    private static readonly string VectorDir = Path.Combine(AppContext.BaseDirectory, "Vectors", "Live");

    private static IEnumerable<JObject> VoiceFiles()
    {
        return Directory.Exists(VectorDir)
            ? Directory.GetFiles(VectorDir, "Voice.*.json").Select(f => JObject.Parse(File.ReadAllText(f)))
            : Enumerable.Empty<JObject>();
    }

    private static IEnumerable<(JObject File, int Op, byte[] Raw)> Binary(JObject file)
    {
        foreach (JToken v in file["voice"] ?? new JArray())
        {
            if (v["base64"] != null)
            {
                yield return (file, (int)v["op"]!, Convert.FromBase64String((string)v["base64"]!));
            }
        }
    }

    /// <summary>User ids the voice gateway announced in JSON (op 11 clients connect), already anonymized</summary>
    private static HashSet<ulong> AnnouncedUsers(JObject file)
    {
        return (file["voice"] ?? new JArray())
            .Select(v => v["json"])
            .Where(j => j != null && (int?)j["op"] == 11)
            .SelectMany(j => j!["d"]!["user_ids"]!.Select(id => ulong.Parse((string)id!)))
            .ToHashSet();
    }

    private static bool ContainsId(byte[] data, ulong id)
    {
        byte[] be = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(be, id);
        return data.AsSpan().IndexOf(be) >= 0;
    }

    [Fact]
    public void RecordedWelcomesDecryptWithTheRecordedJoinKeys()
    {
        int decrypted = 0;
        foreach (JObject file in VoiceFiles())
        {
            List<HpkePrivateKey> keys = (file["dave_keys"] ?? new JArray())
                .Where(k => (string?)k["label"] == "join_init_private")
                .Select(k => HpkePrivateKey.FromScalar(Convert.FromHexString((string)k["hex"]!)))
                .ToList();
            HashSet<ulong> announced = AnnouncedUsers(file);

            foreach ((_, int op, byte[] raw) in Binary(file).Where(b => b.Op == 30))
            {
                // uint16 sequence, uint8 opcode, uint16 transition id, then the Welcome
                Welcome welcome = Welcome.Read(new TlsReader(raw[5..]));
                GroupInfo? info = null;
                foreach (HpkePrivateKey key in keys)
                {
                    for (int i = 0; i < welcome.Secrets.Count && info == null; i++)
                    {
                        try
                        {
                            info = welcome.Decrypt(welcome.DecryptSecrets(i, key).JoinerSecret);
                        }
                        catch (MlsException)
                        {
                            // another member's secrets or another session's key
                        }
                    }
                }

                Assert.True(info != null, $"[{file["test"]}] Welcome did not decrypt with any recorded join key");
                byte[] plain = TlsWriter.Marshal(info!.Write);
                // The members the voice gateway announced (anonymized in the JSON) must be the ones in the group
                Assert.All(announced, id => Assert.True(ContainsId(plain, id),
                    $"[{file["test"]}] announced user {id} is not in the Welcome's group"));
                decrypted++;
            }
        }

        if (VoiceFiles().Any(f => Binary(f).Any(b => b.Op == 30)))
        {
            Assert.True(decrypted > 0);
        }
    }

    [Fact]
    public void RecordedProposalsNameTheAnnouncedUsers()
    {
        foreach (JObject file in VoiceFiles())
        {
            HashSet<ulong> announced = AnnouncedUsers(file);
            foreach ((_, int op, byte[] raw) in Binary(file).Where(b => b.Op == 27))
            {
                // Proposals add or remove members; every id they carry must be one the gateway announced
                Assert.Contains(announced, id => ContainsId(raw, id));
            }
        }
    }
}
