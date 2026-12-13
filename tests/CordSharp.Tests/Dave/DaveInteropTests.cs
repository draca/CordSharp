using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using CordSharp.Voice.Dave;
using CordSharp.Voice.Dave.Mls;
using Newtonsoft.Json.Linq;
using MlsKeyPackage = CordSharp.Voice.Dave.Mls.KeyPackage;

namespace CordSharp.Tests.Dave;

/// <summary>
///     CordSharp's DAVE against Davey (@snazzah/davey), an independent DAVE implementation in Rust (on OpenMLS). The
///     test plays Discord's voice server, the MLS external sender: it hands out key packages as Add and Remove
///     proposals and forwards commits and welcomes, as the voice gateway does with opcodes 25 to 30. Both sides must
///     reach the same epoch authenticator and decrypt each other's Opus frames.
///     Needs Node and <c>npm ci</c> in CordSharp.Tests/Interop; skipped without them.
/// </summary>
public class DaveInteropTests
{
    private const ulong ChannelId = 1_000_000_000_000_000_001;
    private const ulong CordSharpUser = 1_111_111_111_111_111_111;
    private const ulong DaveyUser = 2_222_222_222_222_222_222;
    private const ulong DaveyUser2 = 3_333_333_333_333_333_333;

    private static readonly byte[] OpusFrame = Enumerable.Range(0, 120).Select(i => (byte)(i * 7 + 3)).ToArray();

    [InteropFact]
    public void CordSharpCommitsAndDaveyJoins()
    {
        using VoiceServer server = new();
        using Member ours = server.CordSharp(CordSharpUser);
        using Member davey = server.Davey("b", DaveyUser);

        CommitResult commit = server.Propose(ours, [davey.Add(server)], others: []);
        server.Announce(commit, members: [ours], joiners: [davey]);

        server.AssertSameGroup(1, ours, davey);
        AssertMediaBothWays(ours, davey);

        // The tag covers the frame: one flipped byte and Davey refuses it
        byte[] tampered = ours.Encrypt(OpusFrame);
        tampered[3] ^= 0x01;
        Assert.ThrowsAny<Exception>(() => davey.Decrypt(ours.UserId, tampered));
    }

    [InteropFact]
    public void DaveyCommitsAndCordSharpJoins()
    {
        using VoiceServer server = new();
        using Member davey = server.Davey("b", DaveyUser);
        using Member ours = server.CordSharp(CordSharpUser);

        CommitResult commit = server.Propose(davey, [ours.Add(server)], others: []);
        server.Announce(commit, members: [davey], joiners: [ours]);

        server.AssertSameGroup(1, ours, davey);
        AssertMediaBothWays(ours, davey);
    }

    [InteropFact]
    public void CordSharpFollowsDaveyCommitsForAThirdMemberAndARemove()
    {
        using VoiceServer server = new();
        using Member ours = server.CordSharp(CordSharpUser);
        using Member davey = server.Davey("b", DaveyUser);
        using Member third = server.Davey("c", DaveyUser2);

        server.Announce(server.Propose(ours, [davey.Add(server)], others: []), members: [ours], joiners: [davey]);

        // Epoch 1 -> 2: Davey's commit adds the third member, CordSharp only processes it
        CommitResult add = server.Propose(davey, [third.Add(server)], others: [ours]);
        server.Announce(add, members: [ours, davey], joiners: [third]);
        server.AssertSameGroup(2, ours, davey, third);
        AssertMediaBothWays(ours, third);

        // Epoch 2 -> 3: CordSharp removes the third member, Davey follows
        CommitResult remove = server.Propose(ours, [third.Remove(server)], others: [davey]);
        server.Announce(remove, members: [ours, davey], joiners: []);
        server.AssertSameGroup(3, ours, davey);
        AssertMediaBothWays(ours, davey);
    }

    private static void AssertMediaBothWays(Member a, Member b)
    {
        foreach ((Member from, Member to) in new[] { (a, b), (b, a) })
        {
            byte[] sent = from.Encrypt(OpusFrame);
            // Encrypted, not passed through: the frame is followed by a DAVE trailer ending in the 0xFAFA marker,
            // and the payload no longer reads as the frame
            Assert.True(sent.Length > OpusFrame.Length, "no DAVE trailer");
            Assert.Equal([0xFA, 0xFA], sent[^2..]);
            Assert.NotEqual(OpusFrame, sent[..OpusFrame.Length]);
            Assert.Equal(OpusFrame, to.Decrypt(from.UserId, sent));
        }
    }

    /// <summary>The commit (and welcome) a member made from proposals</summary>
    private sealed record CommitResult(byte[] Commit, byte[]? Welcome);

    /// <summary>Discord's voice server: the external sender, and the relay for commits and welcomes</summary>
    private sealed class VoiceServer : IDisposable
    {
        private readonly SignaturePrivateKey key = SignaturePrivateKey.Generate();
        private readonly List<Member> members = [];
        private Davey? davey;
        private ushort transitionId;

        public ulong Epoch { get; private set; }

        public byte[] ExternalSender => TlsWriter.Marshal(new ExternalSender
        {
            SignatureKey = key.PublicKey, Credential = Credential.Basic([0, 0, 0, 0, 0, 0, 0, 0])
        }.Write);

        public byte[] GroupId => BigEndian(ChannelId);

        public ulong[] UserIds => members.Select(m => m.UserId).ToArray();

        public Member CordSharp(ulong userId)
        {
            return Register(new CordSharpMember(this, userId));
        }

        public Member Davey(string name, ulong userId)
        {
            davey ??= new Davey();
            return Register(new DaveyMember(davey, name, this, userId));
        }

        private Member Register(Member member)
        {
            members.Add(member);
            return member;
        }

        /// <summary>An external proposal of the current epoch, as an MLSMessage</summary>
        public MlsPublicMessage Proposal(Proposal proposal)
        {
            FramedContent content = new()
            {
                GroupId = GroupId,
                Epoch = Epoch,
                Sender = new Sender { Type = SenderType.External, Index = 0 },
                ContentType = ContentType.Proposal,
                Proposal = proposal
            };
            // An external sender's signature does not cover the group context
            return new MlsPublicMessage { Content = AuthenticatedContent.Sign(content, key, new GroupContext()) };
        }

        /// <summary>Opcode 27 to every member; the committer's commit is the one the server picks</summary>
        public CommitResult Propose(Member committer, List<MlsPublicMessage> proposals, List<Member> others)
        {
            byte[] vector = TlsWriter.Marshal(w => w.Vector(proposals, (x, p) => p.Write(x)));
            foreach (Member other in others)
            {
                other.ProcessProposals(vector, UserIds);
            }

            return committer.ProcessProposals(vector, UserIds) ?? throw new Exception("No commit made");
        }

        /// <summary>Opcode 29 to the members, opcode 30 to the joiners, then the transition</summary>
        public void Announce(CommitResult commit, List<Member> members, List<Member> joiners)
        {
            foreach (Member member in members)
            {
                member.ProcessCommit(commit.Commit);
            }

            foreach (Member joiner in joiners)
            {
                joiner.ProcessWelcome(commit.Welcome ?? throw new Exception("No welcome"), UserIds);
            }

            transitionId++;
            foreach (Member member in members.Concat(joiners))
            {
                member.Transition(transitionId);
            }

            Epoch++;
        }

        public void AssertSameGroup(ulong epoch, params Member[] group)
        {
            Assert.Equal(epoch, Epoch);
            byte[] expected = group[0].EpochAuthenticator();
            Assert.NotEmpty(expected);
            foreach (Member member in group.Skip(1))
            {
                Assert.Equal(expected, member.EpochAuthenticator());
            }
        }

        public void Dispose()
        {
            davey?.Dispose();
        }
    }

    private abstract class Member(VoiceServer server, ulong userId) : IDisposable
    {
        protected VoiceServer Server { get; } = server;
        public ulong UserId { get; } = userId;

        public abstract byte[] KeyPackage();
        public abstract CommitResult? ProcessProposals(byte[] proposalVector, ulong[] recognized);
        public abstract void ProcessCommit(byte[] commit);
        public abstract void ProcessWelcome(byte[] welcome, ulong[] recognized);
        public abstract void Transition(ushort id);
        public abstract byte[] EpochAuthenticator();
        public abstract uint LeafIndex();
        public abstract byte[] Encrypt(byte[] frame);
        public abstract byte[] Decrypt(ulong sender, byte[] frame);

        public MlsPublicMessage Add(VoiceServer server)
        {
            byte[] keyPackage = KeyPackage();
            TlsReader r = new(keyPackage);
            // Either a bare KeyPackage or one in an MLSMessage
            if (keyPackage is [0, 1, 0, (byte)WireFormat.KeyPackage, ..])
            {
                r.U16();
                r.U16();
            }

            return server.Proposal(new Proposal { Type = ProposalType.Add, Add = MlsKeyPackage.Read(r) });
        }

        public MlsPublicMessage Remove(VoiceServer server)
        {
            return server.Proposal(new Proposal { Type = ProposalType.Remove, Removed = LeafIndex() });
        }

        public virtual void Dispose()
        {
        }
    }

    private sealed class CordSharpMember : Member
    {
        private readonly DaveLogger log = new(null);
        private readonly DaveSession session;
        private readonly DaveEncryptor encryptor;
        private readonly Dictionary<ulong, DaveDecryptor> decryptors = [];

        public CordSharpMember(VoiceServer server, ulong userId) : base(server, userId)
        {
            session = new DaveSession(log);
            session.Initialize(1, ChannelId, userId);
            session.SetExternalSender(server.ExternalSender);
            encryptor = new DaveEncryptor(log);
        }

        public override byte[] KeyPackage() => session.GetMarshalledKeyPackage();

        public override CommitResult? ProcessProposals(byte[] proposalVector, ulong[] recognized)
        {
            byte[]? output = session.ProcessProposals(Bytes.Concat([0], proposalVector), recognized);
            if (output == null)
            {
                return null;
            }

            // The commit is an MLSMessage, a welcome follows it when someone was added
            TlsReader r = new(output);
            byte[] commit = MlsPublicMessage.Read(r).Marshal();
            return new CommitResult(commit, output.Length > commit.Length ? output[commit.Length..] : null);
        }

        public override void ProcessCommit(byte[] commit)
        {
            using DaveCommitResult result = session.ProcessCommit(commit);
            Assert.False(result.IsFailed || result.IsIgnored, "CordSharp refused the commit");
        }

        public override void ProcessWelcome(byte[] welcome, ulong[] recognized)
        {
            using DaveWelcomeResult result = session.ProcessWelcome(welcome, recognized);
            Assert.False(result.IsNull, "CordSharp refused the welcome");
        }

        public override void Transition(ushort id)
        {
            encryptor.Ratchet = session.GetKeyRatchet(UserId);
            foreach ((ulong user, DaveDecryptor decryptor) in decryptors)
            {
                decryptor.TransitionToKeyRatchet(session.GetKeyRatchet(user));
            }
        }

        public override byte[] EpochAuthenticator() => session.GetLastEpochAuthenticator();

        public override uint LeafIndex() => throw new NotSupportedException("CordSharp is not removed in these tests");

        public override byte[] Encrypt(byte[] frame)
        {
            Assert.Equal(EncryptorResultCode.Success,
                encryptor.Encrypt(frame, MediaType.Audio, 1, out IMemoryOwner<byte> owner, out int length));
            using (owner)
            {
                return owner.Memory[..length].ToArray();
            }
        }

        public override byte[] Decrypt(ulong sender, byte[] frame)
        {
            if (!decryptors.TryGetValue(sender, out DaveDecryptor? decryptor))
            {
                decryptor = new DaveDecryptor(log);
                decryptor.TransitionToKeyRatchet(session.GetKeyRatchet(sender));
                decryptors[sender] = decryptor;
            }

            Assert.Equal(DecryptorResultCode.Success,
                decryptor.Decrypt(frame, MediaType.Audio, out IMemoryOwner<byte> owner, out int length));
            using (owner)
            {
                return owner.Memory[..length].ToArray();
            }
        }

        public override void Dispose()
        {
            foreach (DaveDecryptor decryptor in decryptors.Values)
            {
                decryptor.Dispose();
            }

            session.Dispose();
        }
    }

    private sealed class DaveyMember : Member
    {
        private readonly Davey davey;
        private readonly string name;

        public DaveyMember(Davey davey, string name, VoiceServer server, ulong userId) : base(server, userId)
        {
            this.davey = davey;
            this.name = name;
            Call("create", new JObject { ["userId"] = userId.ToString(), ["channelId"] = ChannelId.ToString() });
            Call("setExternalSender", new JObject { ["data"] = Convert.ToBase64String(server.ExternalSender) });
        }

        private JObject Call(string cmd, JObject? args = null)
        {
            JObject request = args ?? new JObject();
            request["session"] = name;
            request["cmd"] = cmd;
            return davey.Call(request);
        }

        private static byte[]? Bytes64(JToken? value)
        {
            return value == null || value.Type == JTokenType.Null ? null : Convert.FromBase64String((string)value!);
        }

        private static JArray Ids(ulong[] ids) => new(ids.Select(i => i.ToString()));

        public override byte[] KeyPackage() => Bytes64(Call("keyPackage")["data"])!;

        public override CommitResult? ProcessProposals(byte[] proposalVector, ulong[] recognized)
        {
            JObject result = Call("processProposals", new JObject
            {
                ["data"] = Convert.ToBase64String(proposalVector), ["recognized"] = Ids(recognized)
            });
            byte[]? commit = Bytes64(result["commit"]);
            return commit == null ? null : new CommitResult(commit, Bytes64(result["welcome"]));
        }

        public override void ProcessCommit(byte[] commit)
        {
            Call("processCommit", new JObject { ["data"] = Convert.ToBase64String(commit) });
        }

        public override void ProcessWelcome(byte[] welcome, ulong[] recognized)
        {
            Call("processWelcome", new JObject
            {
                ["data"] = Convert.ToBase64String(welcome), ["recognized"] = Ids(recognized)
            });
        }

        public override void Transition(ushort id)
        {
            Call("transition", new JObject { ["id"] = id });
        }

        public override byte[] EpochAuthenticator() => Bytes64(Call("state")["authenticator"]) ?? [];

        public override uint LeafIndex()
        {
            // Leaves in join order: the server's member list matches the tree as long as nobody left before
            return (uint)Array.IndexOf(Server.UserIds, UserId);
        }

        public override byte[] Encrypt(byte[] frame)
        {
            return Bytes64(Call("encrypt", new JObject { ["data"] = Convert.ToBase64String(frame) })["data"])!;
        }

        public override byte[] Decrypt(ulong sender, byte[] frame)
        {
            return Bytes64(Call("decrypt", new JObject
            {
                ["userId"] = sender.ToString(), ["data"] = Convert.ToBase64String(frame)
            })["data"])!;
        }
    }

    /// <summary>The Node process hosting the Davey sessions</summary>
    private sealed class Davey : IDisposable
    {
        private readonly Process process;

        public Davey()
        {
            process = Process.Start(new ProcessStartInfo("node", "davey-peer.mjs")
            {
                WorkingDirectory = InteropFact.Dir,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            })!;
        }

        public JObject Call(JObject request)
        {
            process.StandardInput.WriteLine(request.ToString(Newtonsoft.Json.Formatting.None));
            process.StandardInput.Flush();
            string line = process.StandardOutput.ReadLine() ??
                          throw new Exception("Davey ended: " + process.StandardError.ReadToEnd());
            JObject reply = JObject.Parse(line);
            if (!(bool)reply["ok"]!)
            {
                throw new Exception($"Davey {request["cmd"]}: {reply["error"]}");
            }

            return reply;
        }

        public void Dispose()
        {
            process.StandardInput.Close();
            if (!process.WaitForExit(5000))
            {
                process.Kill();
            }

            process.Dispose();
        }
    }

    private static byte[] BigEndian(ulong value)
    {
        byte[] bytes = BitConverter.GetBytes(value);
        if (BitConverter.IsLittleEndian)
        {
            Array.Reverse(bytes);
        }

        return bytes;
    }
}

/// <summary>A fact that runs only when Node and the Davey package (npm ci in tests/CordSharp.Tests/Interop) are there</summary>
public sealed class InteropFact : FactAttribute
{
    public static readonly string Dir = Path.Combine(SourceDir(), "..", "Interop");

    public InteropFact()
    {
        // CI sets CORDSHARP_REQUIRE_INTEROP so a missing install fails instead of skipping
        if (!Directory.Exists(Path.Combine(Dir, "node_modules", "@snazzah", "davey")) &&
            Environment.GetEnvironmentVariable("CORDSHARP_REQUIRE_INTEROP") != "1")
        {
            Skip = "Davey not installed: run npm ci in tests/CordSharp.Tests/Interop";
        }
    }

    private static string SourceDir([CallerFilePath] string path = "")
    {
        return Path.GetDirectoryName(path)!;
    }
}
