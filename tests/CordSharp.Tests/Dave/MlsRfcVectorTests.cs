using CordSharp.Voice.Dave.Mls;
using MlsWelcome = CordSharp.Voice.Dave.Mls.Welcome;
using Tree = CordSharp.Voice.Dave.Mls.TreeMath;
using Newtonsoft.Json.Linq;

namespace CordSharp.Tests.Dave;

/// <summary>
///     The MLS code against the official RFC 9420 interop test vectors (mlswg/mls-implementations, see
///     Vectors/Mls/README.md), cipher suite 2 (P-256, AES-128-GCM, SHA-256), the one DAVE uses. Each test reads
///     every suite-2 case of its file.
/// </summary>
public class MlsRfcVectorTests
{
    private static readonly string VectorDir = Path.Combine(AppContext.BaseDirectory, "Vectors", "Mls");

    private static List<JObject> Load(string name)
    {
        JArray cases = JArray.Parse(File.ReadAllText(Path.Combine(VectorDir, name + ".json")));
        Assert.NotEmpty(cases);
        return cases.Cast<JObject>().ToList();
    }

    private static byte[] Hex(JToken? value)
    {
        return Convert.FromHexString((string)value!);
    }

    /// <summary>The body of an MLSMessage of the given wire format (RFC 9420 §6)</summary>
    private static TlsReader Unwrap(byte[] message, WireFormat expected)
    {
        TlsReader r = new(message);
        Assert.Equal(1, r.U16());
        Assert.Equal((ushort)expected, r.U16());
        return r;
    }

    private static GroupContext Context(JObject v, ulong epoch, byte[] treeHash)
    {
        return new GroupContext
        {
            GroupId = Hex(v["group_id"]),
            Epoch = epoch,
            TreeHash = treeHash,
            ConfirmedTranscriptHash = Hex(v["confirmed_transcript_hash"])
        };
    }

    [Fact]
    public void CryptoBasics()
    {
        foreach (JObject v in Load("crypto-basics"))
        {
            JToken refHash = v["ref_hash"]!;
            Assert.Equal(Hex(refHash["out"]), Suite.RefHash((string)refHash["label"]!, Hex(refHash["value"])));

            JToken expand = v["expand_with_label"]!;
            Assert.Equal(Hex(expand["out"]), Suite.ExpandWithLabel(Hex(expand["secret"]), (string)expand["label"]!,
                Hex(expand["context"]), (int)expand["length"]!));

            JToken derive = v["derive_secret"]!;
            Assert.Equal(Hex(derive["out"]), Suite.DeriveSecret(Hex(derive["secret"]), (string)derive["label"]!));

            JToken tree = v["derive_tree_secret"]!;
            Assert.Equal(Hex(tree["out"]), Suite.DeriveTreeSecret(Hex(tree["secret"]), (string)tree["label"]!,
                (uint)tree["generation"]!, (int)tree["length"]!));

            JToken sign = v["sign_with_label"]!;
            Assert.True(Suite.VerifyWithLabel(Hex(sign["pub"]), (string)sign["label"]!, Hex(sign["content"]),
                Hex(sign["signature"])));
            Assert.False(Suite.VerifyWithLabel(Hex(sign["pub"]), "other label", Hex(sign["content"]),
                Hex(sign["signature"])));

            JToken encrypt = v["encrypt_with_label"]!;
            HpkePrivateKey priv = HpkePrivateKey.FromScalar(Hex(encrypt["priv"]));
            Assert.Equal(Hex(encrypt["pub"]), priv.PublicKey);
            byte[] plaintext = Suite.DecryptWithLabel(priv, (string)encrypt["label"]!, Hex(encrypt["context"]),
                new HpkeCiphertext(Hex(encrypt["kem_output"]), Hex(encrypt["ciphertext"])));
            Assert.Equal(Hex(encrypt["plaintext"]), plaintext);
        }
    }

    [Fact]
    public void TreeMath()
    {
        foreach (JObject v in Load("tree-math"))
        {
            uint leaves = (uint)v["n_leaves"]!;
            Assert.Equal((uint)v["n_nodes"]!, Tree.NodeWidth(leaves));
            Assert.Equal((uint)v["root"]!, Tree.Root(leaves));
            for (uint x = 0; x < (uint)v["n_nodes"]!; x++)
            {
                Check(v["left"]![(int)x]!, () => Tree.Left(x));
                Check(v["right"]![(int)x]!, () => Tree.Right(x));
                Check(v["parent"]![(int)x]!, () => Tree.Parent(x));
                Check(v["sibling"]![(int)x]!, () => Tree.Sibling(x));
            }
        }

        // null in the vectors: leaves have no children, the root no parent or sibling
        static void Check(JToken expected, Func<uint> actual)
        {
            if (expected.Type != JTokenType.Null)
            {
                Assert.Equal((uint)expected, actual());
            }
        }
    }

    [Fact]
    public void KeySchedule()
    {
        foreach (JObject v in Load("key-schedule"))
        {
            byte[] groupId = Hex(v["group_id"]);
            byte[] initSecret = Hex(v["initial_init_secret"]);
            ulong epoch = 0;
            foreach (JToken e in v["epochs"]!)
            {
                byte[] context = new GroupContext
                {
                    GroupId = groupId,
                    Epoch = epoch,
                    TreeHash = Hex(e["tree_hash"]),
                    ConfirmedTranscriptHash = Hex(e["confirmed_transcript_hash"])
                }.Marshal();
                Assert.Equal(Hex(e["group_context"]), context);

                KeyScheduleEpoch keys = KeyScheduleEpoch.FromInit(initSecret, Hex(e["commit_secret"]),
                    Hex(e["psk_secret"]), context);
                Assert.Equal(Hex(e["joiner_secret"]), keys.JoinerSecret);
                Assert.Equal(Hex(e["exporter_secret"]), keys.ExporterSecret);
                Assert.Equal(Hex(e["epoch_authenticator"]), keys.EpochAuthenticator);
                Assert.Equal(Hex(e["confirmation_key"]), keys.ConfirmationKey);
                Assert.Equal(Hex(e["membership_key"]), keys.MembershipKey);
                Assert.Equal(Hex(e["init_secret"]), keys.InitSecret);

                // The label is a string; the vectors happen to use hex digits as its characters
                JToken exporter = e["exporter"]!;
                Assert.Equal(Hex(exporter["secret"]),
                    keys.Export((string)exporter["label"]!, Hex(exporter["context"]), (int)exporter["length"]!));

                initSecret = keys.InitSecret;
                epoch++;
            }
        }
    }

    [Fact]
    public void SecretTreeApplicationKeys()
    {
        // DAVE derives its media keys with the MLS hash ratchet; the vectors give the application ratchet per leaf
        foreach (JObject v in Load("secret-tree"))
        {
            JArray leaves = (JArray)v["leaves"]!;
            uint leafCount = (uint)leaves.Count;
            for (uint leaf = 0; leaf < leafCount; leaf++)
            {
                byte[] leafSecret = LeafSecret(Hex(v["encryption_secret"]), leafCount, leaf);
                byte[] applicationBase = Suite.ExpandWithLabel(leafSecret, "application", [], Suite.SecretSize);
                HashRatchet ratchet = new(applicationBase, 16, 12);
                foreach (JToken g in leaves[(int)leaf].OrderBy(g => (uint)g["generation"]!))
                {
                    Assert.Equal(Hex(g["application_key"]), ratchet.GetKey((uint)g["generation"]!));
                }
            }
        }

        static byte[] LeafSecret(byte[] secret, uint leafCount, uint leaf)
        {
            uint node = Tree.Root(leafCount);
            while (node != 2 * leaf)
            {
                bool left = 2 * leaf < node;
                secret = Suite.ExpandWithLabel(secret, "tree", left ? "left"u8.ToArray() : "right"u8.ToArray(),
                    Suite.SecretSize);
                node = left ? Tree.Left(node) : Tree.Right(node);
            }

            return secret;
        }
    }

    [Fact]
    public void TranscriptHashes()
    {
        foreach (JObject v in Load("transcript-hashes"))
        {
            AuthenticatedContent ac = AuthenticatedContent.Read(new TlsReader(Hex(v["authenticated_content"])));
            TranscriptHash transcript = new() { Interim = Hex(v["interim_transcript_hash_before"]) };

            transcript.UpdateConfirmed(ac);
            transcript.UpdateInterim(ac);

            Assert.Equal(Hex(v["confirmed_transcript_hash_after"]), transcript.Confirmed);
            Assert.Equal(Hex(v["interim_transcript_hash_after"]), transcript.Interim);
            Assert.Equal(ac.ConfirmationTag, Suite.Hmac(Hex(v["confirmation_key"]), transcript.Confirmed));
        }
    }

    [Fact]
    public void Welcome()
    {
        foreach (JObject v in Load("welcome"))
        {
            KeyPackage keyPackage = KeyPackage.Read(Unwrap(Hex(v["key_package"]), WireFormat.KeyPackage));
            MlsWelcome welcome =
                MlsWelcome.Read(Unwrap(Hex(v["welcome"]), WireFormat.Welcome));

            int index = welcome.Find(keyPackage) ?? throw new Exception("Welcome is not for the key package");
            GroupSecrets secrets = welcome.DecryptSecrets(index, HpkePrivateKey.FromScalar(Hex(v["init_priv"])));
            GroupInfo groupInfo = welcome.Decrypt(secrets.JoinerSecret);

            Assert.True(groupInfo.Verify(Hex(v["signer_pub"])));
            KeyScheduleEpoch keys = KeyScheduleEpoch.FromJoiner(secrets.JoinerSecret, groupInfo.GroupContext.Marshal());
            Assert.Equal(groupInfo.ConfirmationTag,
                keys.ConfirmationTag(groupInfo.GroupContext.ConfirmedTranscriptHash));
        }
    }

    [Fact]
    public void TreeValidation()
    {
        foreach (JObject v in Load("tree-validation"))
        {
            TreeKemPublicKey tree = TreeKemPublicKey.Read(new TlsReader(Hex(v["tree"])));
            JArray hashes = (JArray)v["tree_hashes"]!;
            JArray resolutions = (JArray)v["resolutions"]!;
            for (uint n = 0; n < hashes.Count; n++)
            {
                Assert.Equal(Hex(hashes[(int)n]), tree.TreeHash(n));
                Assert.Equal(resolutions[(int)n].Select(x => (uint)x), tree.Resolve(n));
            }

            Assert.True(tree.ParentHashValid());
            byte[] groupId = Hex(v["group_id"]);
            foreach ((uint i, LeafNode leaf) in tree.Leaves())
            {
                bool bound = leaf.Source is LeafNodeSource.Commit or LeafNodeSource.Update;
                Assert.True(leaf.Verify(bound ? groupId : null, bound ? i : null), $"leaf {i} signature");
            }
        }
    }

    [Fact]
    public void TreeKem()
    {
        int decapsulated = 0;
        foreach (JObject v in Load("treekem"))
        {
            byte[] treeBytes = Hex(v["ratchet_tree"]);
            foreach (JToken p in v["update_paths"]!)
            {
                uint sender = (uint)p["sender"]!;
                UpdatePath path = UpdatePath.Read(new TlsReader(Hex(p["update_path"])));
                TreeKemPublicKey tree = TreeKemPublicKey.Read(new TlsReader(treeBytes));

                Assert.True(tree.ParentHashValid(sender, path), "parent hash of the update path");
                tree.Merge(sender, path);
                byte[] treeHash = tree.RootHash();
                Assert.Equal(Hex(p["tree_hash_after"]), treeHash);
                byte[] context = Context(v, (ulong)v["epoch"]!, treeHash).Marshal();

                foreach (JToken leaf in v["leaves_private"]!)
                {
                    uint index = (uint)leaf["index"]!;
                    if (index == sender)
                    {
                        continue;
                    }

                    TreeKemPrivateKey priv = PrivateKey(leaf);
                    priv.Decap(sender, tree, context, path, []);
                    Assert.Equal(Hex(p["commit_secret"]), priv.UpdateSecret);
                    Assert.Equal(Hex(p["path_secrets"]![(int)index]), priv.SharedPathSecret(sender));
                    decapsulated++;
                }
            }
        }

        Assert.True(decapsulated > 0);
    }

    /// <summary>A member's private tree state from the vector: its leaf key and the path secrets it holds</summary>
    private static TreeKemPrivateKey PrivateKey(JToken leaf)
    {
        TreeKemPrivateKey priv = TreeKemPrivateKey.Solo((uint)leaf["index"]!,
            HpkePrivateKey.FromScalar(Hex(leaf["encryption_priv"])));
        foreach (JToken s in leaf["path_secrets"]!)
        {
            priv.PathSecrets[(uint)s["node"]!] = Hex(s["path_secret"]);
        }

        return priv;
    }

    [Fact]
    public void PassiveClientWelcome()
    {
        // Joining a group made by another implementation; the cases with external PSKs need PSK support, which DAVE
        // never uses
        List<JObject> cases = Load("passive-client-welcome").Where(v => !v["external_psks"]!.Any()).ToList();
        Assert.NotEmpty(cases);
        foreach (JObject v in cases)
        {
            KeyPackage keyPackage = KeyPackage.Read(Unwrap(Hex(v["key_package"]), WireFormat.KeyPackage));
            MlsWelcome welcome =
                MlsWelcome.Read(Unwrap(Hex(v["welcome"]), WireFormat.Welcome));
            TreeKemPublicKey? tree = v["ratchet_tree"]!.Type == JTokenType.Null
                ? null
                : TreeKemPublicKey.Read(new TlsReader(Hex(v["ratchet_tree"])));

            MlsState state = MlsState.Join(HpkePrivateKey.FromScalar(Hex(v["init_priv"])),
                HpkePrivateKey.FromScalar(Hex(v["encryption_priv"])), SignaturePrivateKey.Generate(), keyPackage,
                welcome, tree);

            Assert.Equal(Hex(v["initial_epoch_authenticator"]), state.EpochAuthenticator);
        }
    }
}
