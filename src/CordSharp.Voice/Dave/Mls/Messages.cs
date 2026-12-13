using System.Collections.Generic;
using System.Linq;

namespace CordSharp.Voice.Dave.Mls
{
    // Wire structures from RFC 9420, limited to what DAVE uses (ciphersuite 2, basic credentials,
    // PublicMessage framing, Add/Update/Remove proposals). Field order and encodings follow mlspp.

    internal static class SignLabel
    {
        public const string FramedContent = "FramedContentTBS";
        public const string LeafNode = "LeafNodeTBS";
        public const string KeyPackage = "KeyPackageTBS";
        public const string GroupInfo = "GroupInfoTBS";
    }

    internal static class EncryptLabel
    {
        public const string UpdatePathNode = "UpdatePathNode";
        public const string Welcome = "Welcome";
    }

    internal static class ExtensionType
    {
        public const ushort ApplicationId = 1;
        public const ushort RatchetTree = 2;
        public const ushort RequiredCapabilities = 3;
        public const ushort ExternalPub = 4;
        public const ushort ExternalSenders = 5;

        public static readonly ushort[] Defaults =
            [ApplicationId, RatchetTree, RequiredCapabilities, ExternalPub, ExternalSenders];
    }

    internal static class ProposalType
    {
        public const ushort Add = 1;
        public const ushort Update = 2;
        public const ushort Remove = 3;
        public const ushort Psk = 4;
        public const ushort ReInit = 5;
        public const ushort ExternalInit = 6;
        public const ushort GroupContextExtensions = 7;

        public static readonly ushort[] Defaults = [Add, Update, Remove, Psk, ReInit, ExternalInit, GroupContextExtensions];
    }

    internal static class CredentialType
    {
        public const ushort Basic = 1;
    }

    internal enum WireFormat : ushort
    {
        PublicMessage = 1,
        PrivateMessage = 2,
        Welcome = 3,
        GroupInfo = 4,
        KeyPackage = 5
    }

    internal enum ContentType : byte
    {
        Application = 1,
        Proposal = 2,
        Commit = 3
    }

    internal enum SenderType : byte
    {
        Member = 1,
        External = 2,
        NewMemberProposal = 3,
        NewMemberCommit = 4
    }

    internal enum LeafNodeSource : byte
    {
        KeyPackage = 1,
        Update = 2,
        Commit = 3
    }

    internal sealed class Credential
    {
        public ushort Type { get; init; } = CredentialType.Basic;
        public byte[] Identity { get; init; } = [];

        public static Credential Basic(byte[] identity)
        {
            return new Credential { Type = CredentialType.Basic, Identity = identity };
        }

        public void Write(TlsWriter w)
        {
            w.U16(Type);
            w.Opaque(Identity);
        }

        public static Credential Read(TlsReader r)
        {
            ushort type = r.U16();
            if (type != CredentialType.Basic)
            {
                throw new MlsException($"Unsupported credential type {type}");
            }

            return new Credential { Type = type, Identity = r.Opaque() };
        }

        public bool SameAs(Credential other)
        {
            return Type == other.Type && Bytes.Eq(Identity, other.Identity);
        }
    }

    internal sealed class Extension
    {
        public ushort Type { get; init; }
        public byte[] Data { get; init; } = [];

        public void Write(TlsWriter w)
        {
            w.U16(Type);
            w.Opaque(Data);
        }

        public static Extension Read(TlsReader r)
        {
            return new Extension { Type = r.U16(), Data = r.Opaque() };
        }
    }

    internal sealed class ExtensionList
    {
        public List<Extension> Extensions { get; init; } = [];

        public void Add(ushort type, byte[] data)
        {
            int index = Extensions.FindIndex(e => e.Type == type);
            Extension ext = new() { Type = type, Data = data };
            if (index >= 0)
            {
                Extensions[index] = ext;
            }
            else
            {
                Extensions.Add(ext);
            }
        }

        public byte[]? Find(ushort type)
        {
            return Extensions.FirstOrDefault(e => e.Type == type)?.Data;
        }

        public void Write(TlsWriter w)
        {
            w.Vector(Extensions, (x, e) => e.Write(x));
        }

        public static ExtensionList Read(TlsReader r)
        {
            return new ExtensionList { Extensions = r.Vector(Extension.Read) };
        }
    }

    internal sealed class Capabilities
    {
        public List<ushort> Versions { get; init; } = [];
        public List<ushort> CipherSuites { get; init; } = [];
        public List<ushort> Extensions { get; init; } = [];
        public List<ushort> Proposals { get; init; } = [];
        public List<ushort> Credentials { get; init; } = [];

        public bool ExtensionsSupported(IEnumerable<ushort> required)
        {
            return required.All(t => ExtensionType.Defaults.Contains(t) || Extensions.Contains(t));
        }

        public bool ProposalsSupported(IEnumerable<ushort> required)
        {
            return required.All(t => ProposalType.Defaults.Contains(t) || Proposals.Contains(t));
        }

        public void Write(TlsWriter w)
        {
            foreach (List<ushort> list in new[] { Versions, CipherSuites, Extensions, Proposals, Credentials })
            {
                w.Vector(list, (x, v) => x.U16(v));
            }
        }

        public static Capabilities Read(TlsReader r)
        {
            return new Capabilities
            {
                Versions = r.Vector(x => x.U16()),
                CipherSuites = r.Vector(x => x.U16()),
                Extensions = r.Vector(x => x.U16()),
                Proposals = r.Vector(x => x.U16()),
                Credentials = r.Vector(x => x.U16())
            };
        }
    }

    internal sealed class LeafNode
    {
        public byte[] EncryptionKey { get; set; } = [];
        public byte[] SignatureKey { get; set; } = [];
        public Credential Credential { get; set; } = new();
        public Capabilities Capabilities { get; set; } = new();
        public LeafNodeSource Source { get; set; } = LeafNodeSource.KeyPackage;
        public ulong NotBefore { get; set; }
        public ulong NotAfter { get; set; } = ulong.MaxValue;
        public byte[] ParentHash { get; set; } = [];
        public ExtensionList Extensions { get; set; } = new();
        public byte[] Signature { get; set; } = [];

        public LeafNode Clone()
        {
            return Read(new TlsReader(TlsWriter.Marshal(Write)));
        }

        private void WriteTbsBody(TlsWriter w)
        {
            w.Opaque(EncryptionKey);
            w.Opaque(SignatureKey);
            Credential.Write(w);
            Capabilities.Write(w);
            w.U8((byte)Source);
            switch (Source)
            {
                case LeafNodeSource.KeyPackage:
                    w.U64(NotBefore);
                    w.U64(NotAfter);
                    break;
                case LeafNodeSource.Update:
                    break;
                case LeafNodeSource.Commit:
                    w.Opaque(ParentHash);
                    break;
            }

            Extensions.Write(w);
        }

        private byte[] ToBeSigned(byte[]? groupId, uint? leafIndex)
        {
            return TlsWriter.Marshal(w =>
            {
                WriteTbsBody(w);
                if (Source is LeafNodeSource.Update or LeafNodeSource.Commit)
                {
                    w.Opaque(groupId ?? throw new MlsException("Missing member binding"));
                    w.U32(leafIndex ?? throw new MlsException("Missing member binding"));
                }
            });
        }

        public void Sign(SignaturePrivateKey priv, byte[]? groupId, uint? leafIndex)
        {
            if (!Bytes.Eq(priv.PublicKey, SignatureKey))
            {
                throw new MlsException("Signature key mismatch");
            }

            Signature = Suite.SignWithLabel(priv, SignLabel.LeafNode, ToBeSigned(groupId, leafIndex));
        }

        public bool Verify(byte[]? groupId, uint? leafIndex)
        {
            return Suite.VerifyWithLabel(SignatureKey, SignLabel.LeafNode, ToBeSigned(groupId, leafIndex),
                Signature);
        }

        public bool VerifyExtensionSupport(ExtensionList list)
        {
            if (!Capabilities.ExtensionsSupported(list.Extensions.Select(e => e.Type)))
            {
                return false;
            }

            byte[]? required = list.Find(ExtensionType.RequiredCapabilities);
            if (required is null)
            {
                return true;
            }

            TlsReader r = new(required);
            List<ushort> requiredExtensions = r.Vector(x => x.U16());
            List<ushort> requiredProposals = r.Vector(x => x.U16());
            return Capabilities.ExtensionsSupported(requiredExtensions) &&
                   Capabilities.ProposalsSupported(requiredProposals);
        }

        public bool CredentialSupported(Credential credential)
        {
            return Capabilities.Credentials.Contains(credential.Type);
        }

        public void Write(TlsWriter w)
        {
            WriteTbsBody(w);
            w.Opaque(Signature);
        }

        public static LeafNode Read(TlsReader r)
        {
            LeafNode node = new()
            {
                EncryptionKey = r.Opaque(),
                SignatureKey = r.Opaque(),
                Credential = Credential.Read(r),
                Capabilities = Capabilities.Read(r),
                Source = (LeafNodeSource)r.U8()
            };

            switch (node.Source)
            {
                case LeafNodeSource.KeyPackage:
                    node.NotBefore = r.U64();
                    node.NotAfter = r.U64();
                    break;
                case LeafNodeSource.Update:
                    break;
                case LeafNodeSource.Commit:
                    node.ParentHash = r.Opaque();
                    break;
                default:
                    throw new MlsException("Invalid leaf node source");
            }

            node.Extensions = ExtensionList.Read(r);
            node.Signature = r.Opaque();
            return node;
        }

        public byte[] Marshal()
        {
            return TlsWriter.Marshal(Write);
        }
    }

    internal sealed class KeyPackage
    {
        public ushort Version { get; init; } = 1;
        public ushort CipherSuite { get; init; } = Suite.Id;
        public byte[] InitKey { get; init; } = [];
        public LeafNode LeafNode { get; init; } = new();
        public ExtensionList Extensions { get; init; } = new();
        public byte[] Signature { get; set; } = [];

        private byte[] ToBeSigned()
        {
            return TlsWriter.Marshal(w =>
            {
                w.U16(Version);
                w.U16(CipherSuite);
                w.Opaque(InitKey);
                LeafNode.Write(w);
                Extensions.Write(w);
            });
        }

        public void Sign(SignaturePrivateKey priv)
        {
            Signature = Suite.SignWithLabel(priv, SignLabel.KeyPackage, ToBeSigned());
        }

        public bool Verify()
        {
            if (!LeafNode.Verify(null, null) || LeafNode.Source != LeafNodeSource.KeyPackage)
            {
                return false;
            }

            return Suite.VerifyWithLabel(LeafNode.SignatureKey, SignLabel.KeyPackage, ToBeSigned(), Signature);
        }

        public byte[] Ref()
        {
            return Suite.KeyPackageRef(Marshal());
        }

        public void Write(TlsWriter w)
        {
            w.U16(Version);
            w.U16(CipherSuite);
            w.Opaque(InitKey);
            LeafNode.Write(w);
            Extensions.Write(w);
            w.Opaque(Signature);
        }

        public static KeyPackage Read(TlsReader r)
        {
            return new KeyPackage
            {
                Version = r.U16(),
                CipherSuite = r.U16(),
                InitKey = r.Opaque(),
                LeafNode = LeafNode.Read(r),
                Extensions = ExtensionList.Read(r),
                Signature = r.Opaque()
            };
        }

        public byte[] Marshal()
        {
            return TlsWriter.Marshal(Write);
        }
    }

    internal sealed class ParentNode
    {
        public byte[] PublicKey { get; init; } = [];
        public byte[] ParentHash { get; init; } = [];
        public List<uint> UnmergedLeaves { get; init; } = [];

        public ParentNode Clone()
        {
            return new ParentNode { PublicKey = PublicKey, ParentHash = ParentHash, UnmergedLeaves = [..UnmergedLeaves] };
        }

        public void Write(TlsWriter w)
        {
            w.Opaque(PublicKey);
            w.Opaque(ParentHash);
            w.Vector(UnmergedLeaves, (x, l) => x.U32(l));
        }

        public static ParentNode Read(TlsReader r)
        {
            return new ParentNode { PublicKey = r.Opaque(), ParentHash = r.Opaque(), UnmergedLeaves = r.Vector(x => x.U32()) };
        }
    }

    /// <summary>A populated tree node: either a leaf or a parent.</summary>
    internal sealed class Node
    {
        private const byte LeafType = 1;
        private const byte ParentType = 2;

        public LeafNode? Leaf { get; init; }
        public ParentNode? Parent { get; init; }

        public byte[] PublicKey => Leaf?.EncryptionKey ?? Parent!.PublicKey;

        public byte[]? ParentHashValue => Leaf is not null
            ? Leaf.Source == LeafNodeSource.Commit ? Leaf.ParentHash : null
            : Parent!.ParentHash;

        public Node Clone()
        {
            return Leaf is not null ? new Node { Leaf = Leaf.Clone() } : new Node { Parent = Parent!.Clone() };
        }

        public void Write(TlsWriter w)
        {
            if (Leaf is not null)
            {
                w.U8(LeafType);
                Leaf.Write(w);
            }
            else
            {
                w.U8(ParentType);
                Parent!.Write(w);
            }
        }

        public static Node Read(TlsReader r)
        {
            return r.U8() switch
            {
                LeafType => new Node { Leaf = LeafNode.Read(r) },
                ParentType => new Node { Parent = ParentNode.Read(r) },
                _ => throw new MlsException("Invalid node type")
            };
        }
    }

    internal sealed class UpdatePathNode
    {
        public byte[] PublicKey { get; init; } = [];
        public List<HpkeCiphertext> EncryptedPathSecret { get; init; } = [];

        public void Write(TlsWriter w)
        {
            w.Opaque(PublicKey);
            w.Vector(EncryptedPathSecret, (x, c) => c.Write(x));
        }

        public static UpdatePathNode Read(TlsReader r)
        {
            return new UpdatePathNode { PublicKey = r.Opaque(), EncryptedPathSecret = r.Vector(HpkeCiphertext.Read) };
        }
    }

    internal sealed class UpdatePath
    {
        public LeafNode LeafNode { get; init; } = new();
        public List<UpdatePathNode> Nodes { get; init; } = [];

        public void Write(TlsWriter w)
        {
            LeafNode.Write(w);
            w.Vector(Nodes, (x, n) => n.Write(x));
        }

        public static UpdatePath Read(TlsReader r)
        {
            return new UpdatePath { LeafNode = LeafNode.Read(r), Nodes = r.Vector(UpdatePathNode.Read) };
        }
    }

    internal sealed class ExternalSender
    {
        public byte[] SignatureKey { get; init; } = [];
        public Credential Credential { get; init; } = new();

        public void Write(TlsWriter w)
        {
            w.Opaque(SignatureKey);
            Credential.Write(w);
        }

        public static ExternalSender Read(TlsReader r)
        {
            return new ExternalSender { SignatureKey = r.Opaque(), Credential = Credential.Read(r) };
        }

        public bool SameAs(ExternalSender other)
        {
            return Bytes.Eq(SignatureKey, other.SignatureKey) && Credential.SameAs(other.Credential);
        }
    }

    internal sealed class GroupContext
    {
        public ushort Version { get; init; } = 1;
        public ushort CipherSuite { get; init; } = Suite.Id;
        public byte[] GroupId { get; init; } = [];
        public ulong Epoch { get; init; }
        public byte[] TreeHash { get; init; } = [];
        public byte[] ConfirmedTranscriptHash { get; init; } = [];
        public ExtensionList Extensions { get; init; } = new();

        public void Write(TlsWriter w)
        {
            w.U16(Version);
            w.U16(CipherSuite);
            w.Opaque(GroupId);
            w.U64(Epoch);
            w.Opaque(TreeHash);
            w.Opaque(ConfirmedTranscriptHash);
            Extensions.Write(w);
        }

        public static GroupContext Read(TlsReader r)
        {
            return new GroupContext
            {
                Version = r.U16(),
                CipherSuite = r.U16(),
                GroupId = r.Opaque(),
                Epoch = r.U64(),
                TreeHash = r.Opaque(),
                ConfirmedTranscriptHash = r.Opaque(),
                Extensions = ExtensionList.Read(r)
            };
        }

        public byte[] Marshal()
        {
            return TlsWriter.Marshal(Write);
        }
    }

    internal sealed class GroupInfo
    {
        public GroupContext GroupContext { get; init; } = new();
        public ExtensionList Extensions { get; init; } = new();
        public byte[] ConfirmationTag { get; init; } = [];
        public uint Signer { get; set; }
        public byte[] Signature { get; set; } = [];

        private byte[] ToBeSigned()
        {
            return TlsWriter.Marshal(w =>
            {
                GroupContext.Write(w);
                Extensions.Write(w);
                w.Opaque(ConfirmationTag);
                w.U32(Signer);
            });
        }

        public void Sign(uint signer, SignaturePrivateKey priv)
        {
            Signer = signer;
            Signature = Suite.SignWithLabel(priv, SignLabel.GroupInfo, ToBeSigned());
        }

        public bool Verify(byte[] signatureKey)
        {
            return Suite.VerifyWithLabel(signatureKey, SignLabel.GroupInfo, ToBeSigned(), Signature);
        }

        public void Write(TlsWriter w)
        {
            GroupContext.Write(w);
            Extensions.Write(w);
            w.Opaque(ConfirmationTag);
            w.U32(Signer);
            w.Opaque(Signature);
        }

        public static GroupInfo Read(TlsReader r)
        {
            return new GroupInfo
            {
                GroupContext = GroupContext.Read(r),
                Extensions = ExtensionList.Read(r),
                ConfirmationTag = r.Opaque(),
                Signer = r.U32(),
                Signature = r.Opaque()
            };
        }
    }

    internal sealed class GroupSecrets
    {
        public byte[] JoinerSecret { get; init; } = [];
        public byte[]? PathSecret { get; init; }

        public void Write(TlsWriter w)
        {
            w.Opaque(JoinerSecret);
            w.Optional(PathSecret, (x, p) => x.Opaque(p));
            w.Vector(_ => { }); // no PSKs
        }

        public static GroupSecrets Read(TlsReader r)
        {
            byte[] joiner = r.Opaque();
            byte[]? path = r.Optional(x => x.Opaque());
            // psks is a vector<PreSharedKeyID>; DAVE never uses PSKs so it must be empty
            byte[] psks = r.Opaque();
            if (psks.Length != 0)
            {
                throw new MlsException("PSKs are not supported");
            }

            return new GroupSecrets { JoinerSecret = joiner, PathSecret = path };
        }
    }

    internal sealed class EncryptedGroupSecrets
    {
        public byte[] NewMember { get; init; } = [];
        public HpkeCiphertext EncryptedSecrets { get; init; } = new([], []);

        public void Write(TlsWriter w)
        {
            w.Opaque(NewMember);
            EncryptedSecrets.Write(w);
        }

        public static EncryptedGroupSecrets Read(TlsReader r)
        {
            return new EncryptedGroupSecrets { NewMember = r.Opaque(), EncryptedSecrets = HpkeCiphertext.Read(r) };
        }
    }

    internal sealed class Welcome
    {
        public ushort CipherSuite { get; init; } = Suite.Id;
        public List<EncryptedGroupSecrets> Secrets { get; init; } = [];
        public byte[] EncryptedGroupInfo { get; init; } = [];

        private static (byte[] key, byte[] nonce) GroupInfoKeyNonce(byte[] joinerSecret)
        {
            // psk_secret is all-zero because DAVE never uses PSKs
            byte[] welcomeSecret = Suite.DeriveSecret(Suite.Extract(joinerSecret, Suite.Zero), "welcome");
            return (Suite.ExpandWithLabel(welcomeSecret, "key", [], Suite.KeySize),
                Suite.ExpandWithLabel(welcomeSecret, "nonce", [], Suite.NonceSize));
        }

        public static Welcome Create(byte[] joinerSecret, GroupInfo groupInfo, IEnumerable<(KeyPackage kp, byte[]? pathSecret)> joiners)
        {
            (byte[] key, byte[] nonce) = GroupInfoKeyNonce(joinerSecret);
            byte[] encryptedGroupInfo = Suite.AeadSeal(key, nonce, [], TlsWriter.Marshal(groupInfo.Write));

            List<EncryptedGroupSecrets> secrets = [];
            foreach ((KeyPackage kp, byte[]? pathSecret) in joiners)
            {
                GroupSecrets gs = new() { JoinerSecret = joinerSecret, PathSecret = pathSecret };
                HpkeCiphertext ct = Suite.EncryptWithLabel(kp.InitKey, EncryptLabel.Welcome, encryptedGroupInfo,
                    TlsWriter.Marshal(gs.Write));
                secrets.Add(new EncryptedGroupSecrets { NewMember = kp.Ref(), EncryptedSecrets = ct });
            }

            return new Welcome { Secrets = secrets, EncryptedGroupInfo = encryptedGroupInfo };
        }

        public int? Find(KeyPackage kp)
        {
            byte[] kpRef = kp.Ref();
            int index = Secrets.FindIndex(s => Bytes.Eq(s.NewMember, kpRef));
            return index >= 0 ? index : null;
        }

        public GroupSecrets DecryptSecrets(int index, HpkePrivateKey initPriv)
        {
            byte[] data = Suite.DecryptWithLabel(initPriv, EncryptLabel.Welcome, EncryptedGroupInfo,
                Secrets[index].EncryptedSecrets);
            return GroupSecrets.Read(new TlsReader(data));
        }

        public GroupInfo Decrypt(byte[] joinerSecret)
        {
            (byte[] key, byte[] nonce) = GroupInfoKeyNonce(joinerSecret);
            byte[] data = Suite.AeadOpen(key, nonce, [], EncryptedGroupInfo) ??
                          throw new MlsException("Welcome decryption failed");
            return GroupInfo.Read(new TlsReader(data));
        }

        public void Write(TlsWriter w)
        {
            w.U16(CipherSuite);
            w.Vector(Secrets, (x, s) => s.Write(x));
            w.Opaque(EncryptedGroupInfo);
        }

        public static Welcome Read(TlsReader r)
        {
            return new Welcome
            {
                CipherSuite = r.U16(),
                Secrets = r.Vector(EncryptedGroupSecrets.Read),
                EncryptedGroupInfo = r.Opaque()
            };
        }
    }

    internal sealed class Proposal
    {
        public ushort Type { get; init; }
        public KeyPackage? Add { get; init; }
        public LeafNode? Update { get; init; }
        public uint Removed { get; init; }

        public void Write(TlsWriter w)
        {
            w.U16(Type);
            switch (Type)
            {
                case ProposalType.Add:
                    Add!.Write(w);
                    break;
                case ProposalType.Update:
                    Update!.Write(w);
                    break;
                case ProposalType.Remove:
                    w.U32(Removed);
                    break;
                default:
                    throw new MlsException($"Unsupported proposal type {Type}");
            }
        }

        public static Proposal Read(TlsReader r)
        {
            ushort type = r.U16();
            return type switch
            {
                ProposalType.Add => new Proposal { Type = type, Add = KeyPackage.Read(r) },
                ProposalType.Update => new Proposal { Type = type, Update = LeafNode.Read(r) },
                ProposalType.Remove => new Proposal { Type = type, Removed = r.U32() },
                _ => throw new MlsException($"Unsupported proposal type {type}")
            };
        }
    }

    internal sealed class ProposalOrRef
    {
        private const byte ValueType = 1;
        private const byte ReferenceType = 2;

        public Proposal? Proposal { get; init; }
        public byte[]? Reference { get; init; }

        public void Write(TlsWriter w)
        {
            if (Proposal is not null)
            {
                w.U8(ValueType);
                Proposal.Write(w);
            }
            else
            {
                w.U8(ReferenceType);
                w.Opaque(Reference!);
            }
        }

        public static ProposalOrRef Read(TlsReader r)
        {
            return r.U8() switch
            {
                ValueType => new ProposalOrRef { Proposal = Proposal.Read(r) },
                ReferenceType => new ProposalOrRef { Reference = r.Opaque() },
                _ => throw new MlsException("Invalid ProposalOrRef type")
            };
        }
    }

    internal sealed class Commit
    {
        public List<ProposalOrRef> Proposals { get; init; } = [];
        public UpdatePath? Path { get; set; }

        public void Write(TlsWriter w)
        {
            w.Vector(Proposals, (x, p) => p.Write(x));
            w.Optional(Path, (x, p) => p.Write(x));
        }

        public static Commit Read(TlsReader r)
        {
            return new Commit { Proposals = r.Vector(ProposalOrRef.Read), Path = r.Optional(UpdatePath.Read) };
        }
    }

    internal sealed class Sender
    {
        public SenderType Type { get; init; }
        public uint Index { get; init; }

        public void Write(TlsWriter w)
        {
            w.U8((byte)Type);
            if (Type is SenderType.Member or SenderType.External)
            {
                w.U32(Index);
            }
        }

        public static Sender Read(TlsReader r)
        {
            SenderType type = (SenderType)r.U8();
            return type switch
            {
                SenderType.Member or SenderType.External => new Sender { Type = type, Index = r.U32() },
                SenderType.NewMemberProposal or SenderType.NewMemberCommit => new Sender { Type = type },
                _ => throw new MlsException("Invalid sender type")
            };
        }
    }

    /// <summary>FramedContent (mlspp: GroupContent).</summary>
    internal sealed class FramedContent
    {
        public byte[] GroupId { get; init; } = [];
        public ulong Epoch { get; init; }
        public Sender Sender { get; init; } = new();
        public byte[] AuthenticatedData { get; init; } = [];
        public ContentType ContentType { get; init; }
        public Proposal? Proposal { get; init; }
        public Commit? Commit { get; init; }

        public void Write(TlsWriter w)
        {
            w.Opaque(GroupId);
            w.U64(Epoch);
            Sender.Write(w);
            w.Opaque(AuthenticatedData);
            w.U8((byte)ContentType);
            switch (ContentType)
            {
                case ContentType.Proposal:
                    Proposal!.Write(w);
                    break;
                case ContentType.Commit:
                    Commit!.Write(w);
                    break;
                default:
                    throw new MlsException("Unsupported content type");
            }
        }

        public static FramedContent Read(TlsReader r)
        {
            byte[] groupId = r.Opaque();
            ulong epoch = r.U64();
            Sender sender = Sender.Read(r);
            byte[] ad = r.Opaque();
            ContentType type = (ContentType)r.U8();
            return type switch
            {
                ContentType.Proposal => new FramedContent
                {
                    GroupId = groupId, Epoch = epoch, Sender = sender, AuthenticatedData = ad, ContentType = type,
                    Proposal = Proposal.Read(r)
                },
                ContentType.Commit => new FramedContent
                {
                    GroupId = groupId, Epoch = epoch, Sender = sender, AuthenticatedData = ad, ContentType = type,
                    Commit = Commit.Read(r)
                },
                _ => throw new MlsException("Unsupported content type")
            };
        }
    }

    /// <summary>AuthenticatedContent: wire format, framed content and its auth data.</summary>
    internal sealed class AuthenticatedContent
    {
        public WireFormat WireFormat { get; init; } = WireFormat.PublicMessage;
        public FramedContent Content { get; init; } = new();
        public byte[] Signature { get; set; } = [];
        public byte[]? ConfirmationTag { get; set; }

        private void WriteAuth(TlsWriter w)
        {
            w.Opaque(Signature);
            if (Content.ContentType == ContentType.Commit)
            {
                w.Opaque(ConfirmationTag ?? throw new MlsException("Missing confirmation tag"));
            }
        }

        /// <summary>An AuthenticatedContent on its own: wire format, content, auth data (RFC 9420 §6.1)</summary>
        public static AuthenticatedContent Read(TlsReader r)
        {
            AuthenticatedContent ac = new() { WireFormat = (WireFormat)r.U16(), Content = FramedContent.Read(r) };
            ac.ReadAuth(r);
            return ac;
        }

        private void ReadAuth(TlsReader r)
        {
            Signature = r.Opaque();
            if (Content.ContentType == ContentType.Commit)
            {
                ConfirmationTag = r.Opaque();
            }
        }

        private byte[] ToBeSigned(GroupContext context)
        {
            return TlsWriter.Marshal(w => WriteTbs(w, context));
        }

        private void WriteTbs(TlsWriter w, GroupContext context)
        {
            w.U16(1); // mls10
            w.U16((ushort)WireFormat);
            Content.Write(w);
            if (Content.Sender.Type is SenderType.Member or SenderType.NewMemberCommit)
            {
                context.Write(w);
            }
        }

        public static AuthenticatedContent Sign(FramedContent content, SignaturePrivateKey priv, GroupContext context)
        {
            AuthenticatedContent ac = new() { WireFormat = WireFormat.PublicMessage, Content = content };
            ac.Signature = Suite.SignWithLabel(priv, SignLabel.FramedContent, ac.ToBeSigned(context));
            return ac;
        }

        public bool Verify(byte[] signatureKey, GroupContext context)
        {
            return Suite.VerifyWithLabel(signatureKey, SignLabel.FramedContent, ToBeSigned(context), Signature);
        }

        public byte[] MembershipMac(byte[] membershipKey, GroupContext context)
        {
            byte[] tbm = TlsWriter.Marshal(w =>
            {
                WriteTbs(w, context);
                WriteAuth(w);
            });
            return Suite.Hmac(membershipKey, tbm);
        }

        public byte[] ConfirmedTranscriptHashInput()
        {
            return TlsWriter.Marshal(w =>
            {
                w.U16((ushort)WireFormat);
                Content.Write(w);
                w.Opaque(Signature);
            });
        }

        public byte[] InterimTranscriptHashInput()
        {
            return TlsWriter.Marshal(w => w.Opaque(ConfirmationTag!));
        }

        /// <summary>Serialization used for ProposalRef computation.</summary>
        public byte[] Marshal()
        {
            return TlsWriter.Marshal(w =>
            {
                w.U16((ushort)WireFormat);
                Content.Write(w);
                WriteAuth(w);
            });
        }

        public void WritePublicMessage(TlsWriter w, byte[]? membershipTag)
        {
            Content.Write(w);
            WriteAuth(w);
            if (Content.Sender.Type == SenderType.Member)
            {
                w.Opaque(membershipTag ?? throw new MlsException("Missing membership tag"));
            }
        }

        public static (AuthenticatedContent content, byte[]? membershipTag) ReadPublicMessage(TlsReader r)
        {
            AuthenticatedContent ac = new() { WireFormat = WireFormat.PublicMessage, Content = FramedContent.Read(r) };
            ac.ReadAuth(r);
            byte[]? tag = ac.Content.Sender.Type == SenderType.Member ? r.Opaque() : null;
            return (ac, tag);
        }
    }

    /// <summary>An MLSMessage carrying a PublicMessage, the only framing DAVE uses for handshake messages.</summary>
    internal sealed class MlsPublicMessage
    {
        public AuthenticatedContent Content { get; init; } = new();
        public byte[]? MembershipTag { get; init; }

        public void Write(TlsWriter w)
        {
            w.U16(1); // mls10
            w.U16((ushort)WireFormat.PublicMessage);
            Content.WritePublicMessage(w, MembershipTag);
        }

        public static MlsPublicMessage Read(TlsReader r)
        {
            if (r.U16() != 1)
            {
                throw new MlsException("Unsupported MLS version");
            }

            ushort wireFormat = r.U16();
            if (wireFormat != (ushort)WireFormat.PublicMessage)
            {
                throw new MlsException($"Unsupported wire format {wireFormat}");
            }

            (AuthenticatedContent content, byte[]? tag) = AuthenticatedContent.ReadPublicMessage(r);
            return new MlsPublicMessage { Content = content, MembershipTag = tag };
        }

        public byte[] Marshal()
        {
            return TlsWriter.Marshal(Write);
        }
    }
}
