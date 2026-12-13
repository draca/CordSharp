using System.Collections.Generic;
using System.Linq;

namespace CordSharp.Voice.Dave.Mls
{
    /// <summary>
    ///     The secrets of a single epoch (RFC 9420 §8). DAVE never uses PSKs, so psk_secret is zero; the parameter is
    ///     there for the RFC test vectors, which always use one.
    /// </summary>
    internal sealed class KeyScheduleEpoch
    {
        private KeyScheduleEpoch(byte[] joinerSecret, byte[] context, byte[]? pskSecret = null)
        {
            JoinerSecret = joinerSecret;
            byte[] memberSecret = Suite.Extract(joinerSecret, pskSecret ?? Suite.Zero);
            byte[] epochSecret = Suite.ExpandWithLabel(memberSecret, "epoch", context, Suite.SecretSize);
            ExporterSecret = Suite.DeriveSecret(epochSecret, "exporter");
            EpochAuthenticator = Suite.DeriveSecret(epochSecret, "authentication");
            ConfirmationKey = Suite.DeriveSecret(epochSecret, "confirm");
            MembershipKey = Suite.DeriveSecret(epochSecret, "membership");
            InitSecret = Suite.DeriveSecret(epochSecret, "init");
        }

        public byte[] JoinerSecret { get; }
        public byte[] ExporterSecret { get; }
        public byte[] EpochAuthenticator { get; }
        public byte[] ConfirmationKey { get; }
        public byte[] MembershipKey { get; }
        public byte[] InitSecret { get; }

        private static byte[] MakeJoinerSecret(byte[] context, byte[] initSecret, byte[] commitSecret)
        {
            byte[] preJoiner = Suite.Extract(initSecret, commitSecret);
            return Suite.ExpandWithLabel(preJoiner, "joiner", context, Suite.SecretSize);
        }

        public static KeyScheduleEpoch FromJoiner(byte[] joinerSecret, byte[] context)
        {
            return new KeyScheduleEpoch(joinerSecret, context);
        }

        public static KeyScheduleEpoch Initial(byte[] initSecret, byte[] context)
        {
            return new KeyScheduleEpoch(MakeJoinerSecret(context, initSecret, Suite.Zero), context);
        }

        public KeyScheduleEpoch Next(byte[] commitSecret, byte[] context)
        {
            return new KeyScheduleEpoch(MakeJoinerSecret(context, InitSecret, commitSecret), context);
        }

        /// <summary>An epoch from the previous init_secret, with a PSK secret (RFC test vectors only)</summary>
        internal static KeyScheduleEpoch FromInit(byte[] initSecret, byte[] commitSecret, byte[] pskSecret,
            byte[] context)
        {
            return new KeyScheduleEpoch(MakeJoinerSecret(context, initSecret, commitSecret), context, pskSecret);
        }

        public byte[] ConfirmationTag(byte[] confirmedTranscriptHash)
        {
            return Suite.Hmac(ConfirmationKey, confirmedTranscriptHash);
        }

        public byte[] Export(string label, byte[] context, int size)
        {
            byte[] secret = Suite.DeriveSecret(ExporterSecret, label);
            return Suite.ExpandWithLabel(secret, "exported", Suite.Hash(context), size);
        }
    }

    internal sealed class TranscriptHash
    {
        public byte[] Confirmed { get; set; } = [];
        public byte[] Interim { get; set; } = [];

        public TranscriptHash Clone()
        {
            return new TranscriptHash { Confirmed = Confirmed, Interim = Interim };
        }

        public void UpdateConfirmed(AuthenticatedContent ac)
        {
            Confirmed = Suite.Hash(Bytes.Concat(Interim, ac.ConfirmedTranscriptHashInput()));
        }

        public void UpdateInterim(byte[] confirmationTag)
        {
            Interim = Suite.Hash(Bytes.Concat(Confirmed, TlsWriter.Marshal(w => w.Opaque(confirmationTag))));
        }

        public void UpdateInterim(AuthenticatedContent ac)
        {
            Interim = Suite.Hash(Bytes.Concat(Confirmed, ac.InterimTranscriptHashInput()));
        }
    }

    /// <summary>The MLS secret-tree hash ratchet (RFC 9420 §9.1), used by DAVE to derive per-generation media keys.</summary>
    internal sealed class HashRatchet(byte[] baseSecret, int keySize, int nonceSize)
    {
        private readonly Dictionary<uint, byte[]> _cache = [];
        private uint _nextGeneration;
        private byte[] _nextSecret = baseSecret;

        private void Next()
        {
            uint generation = _nextGeneration;
            byte[] key = Suite.DeriveTreeSecret(_nextSecret, "key", generation, keySize);
            // the nonce is derived for parity with mlspp, which advances the same way
            _ = Suite.DeriveTreeSecret(_nextSecret, "nonce", generation, nonceSize);
            byte[] secret = Suite.DeriveTreeSecret(_nextSecret, "secret", generation, Suite.SecretSize);
            _nextGeneration++;
            _nextSecret = secret;
            _cache[generation] = key;
        }

        public byte[] GetKey(uint generation)
        {
            if (_cache.TryGetValue(generation, out byte[]? key))
            {
                return key;
            }

            if (_nextGeneration > generation)
            {
                throw new MlsException("Request for expired key");
            }

            while (_nextGeneration <= generation)
            {
                Next();
            }

            return _cache[generation];
        }

        public void Erase(uint generation)
        {
            _cache.Remove(generation);
        }
    }

    internal sealed class CachedProposal
    {
        public byte[] Ref { get; init; } = [];
        public Proposal Proposal { get; init; } = new();
        public uint? Sender { get; init; }
    }

    /// <summary>
    ///     An MLS group state, ported from mlspp's <c>State</c> and reduced to what DAVE exercises:
    ///     PublicMessage handshakes, external Add/Remove proposals, commits by reference, and Welcome joins.
    /// </summary>
    internal sealed class MlsState
    {
        private MlsState()
        {
        }

        public byte[] GroupId { get; private set; } = [];
        public ulong Epoch { get; private set; }
        public uint Index { get; private set; }
        public ExtensionList Extensions { get; private set; } = new();
        public TreeKemPublicKey Tree { get; private set; } = new();

        private TreeKemPrivateKey _treePriv = null!;
        private TranscriptHash _transcript = new();
        private KeyScheduleEpoch _keySchedule = null!;
        private SignaturePrivateKey _identityPriv = null!;
        private List<CachedProposal> _pendingProposals = [];

        public byte[] EpochAuthenticator => _keySchedule.EpochAuthenticator;

        /// <summary>Creates a new one-member group at epoch 0.</summary>
        public static MlsState Create(byte[] groupId, HpkePrivateKey encPriv, SignaturePrivateKey sigPriv,
            LeafNode leafNode, ExtensionList extensions)
        {
            MlsState state = new()
            {
                GroupId = groupId,
                Epoch = 0,
                Extensions = extensions,
                _identityPriv = sigPriv
            };

            if (!leafNode.VerifyExtensionSupport(extensions))
            {
                throw new MlsException("Client doesn't support required extensions");
            }

            state.Index = state.Tree.AddLeaf(leafNode);
            state._treePriv = TreeKemPrivateKey.Solo(state.Index, encPriv);
            if (!state._treePriv.Consistent(state.Tree))
            {
                throw new MlsException("LeafNode inconsistent with private key");
            }

            byte[] ctx = state.GroupContext().Marshal();
            state._keySchedule = KeyScheduleEpoch.Initial(Suite.RandomBytes(Suite.SecretSize), ctx);
            state._transcript.UpdateInterim(state._keySchedule.ConfirmationTag(state._transcript.Confirmed));
            return state;
        }

        /// <summary>Joins a group from a Welcome message.</summary>
        /// <param name="ratchetTree">The tree when it is sent outside the Welcome (RFC 9420 §12.4.3.3); DAVE always sends it inside</param>
        public static MlsState Join(HpkePrivateKey initPriv, HpkePrivateKey leafPriv, SignaturePrivateKey sigPriv,
            KeyPackage keyPackage, Welcome welcome, TreeKemPublicKey? ratchetTree = null)
        {
            int kpi = welcome.Find(keyPackage) ?? throw new MlsException("Welcome not intended for key package");
            if (keyPackage.CipherSuite != welcome.CipherSuite || welcome.CipherSuite != Suite.Id)
            {
                throw new MlsException("Ciphersuite mismatch");
            }

            GroupSecrets secrets = welcome.DecryptSecrets(kpi, initPriv);
            GroupInfo groupInfo = welcome.Decrypt(secrets.JoinerSecret);
            if (groupInfo.GroupContext.CipherSuite != Suite.Id)
            {
                throw new MlsException("GroupInfo and Welcome ciphersuites disagree");
            }

            byte[]? treeData = groupInfo.Extensions.Find(ExtensionType.RatchetTree);
            TreeKemPublicKey tree = treeData is not null
                ? TreeKemPublicKey.Read(new TlsReader(treeData))
                : ratchetTree?.Clone() ?? throw new MlsException("No tree available");
            if (!Bytes.Eq(tree.RootHash(), groupInfo.GroupContext.TreeHash))
            {
                throw new MlsException("Tree does not match GroupInfo");
            }

            LeafNode signer = tree.GetLeaf(groupInfo.Signer) ?? throw new MlsException("Signer not found");
            if (!groupInfo.Verify(signer.SignatureKey))
            {
                throw new MlsException("Invalid GroupInfo");
            }

            MlsState state = new()
            {
                GroupId = groupInfo.GroupContext.GroupId,
                Epoch = groupInfo.GroupContext.Epoch,
                Extensions = groupInfo.GroupContext.Extensions,
                Tree = tree,
                _identityPriv = sigPriv
            };
            state._transcript.Confirmed = groupInfo.GroupContext.ConfirmedTranscriptHash;
            state._transcript.UpdateInterim(groupInfo.ConfirmationTag);

            if (!state.ValidateTree())
            {
                throw new MlsException("Invalid tree");
            }

            state.Index = tree.Find(keyPackage.LeafNode) ?? throw new MlsException("New joiner not in tree");

            uint ancestor = TreeMath.Ancestor(state.Index, groupInfo.Signer);
            state._treePriv = TreeKemPrivateKey.Joiner(tree, state.Index, leafPriv, ancestor, secrets.PathSecret);

            state._keySchedule = KeyScheduleEpoch.FromJoiner(secrets.JoinerSecret, state.GroupContext().Marshal());
            byte[] confirmationTag = state._keySchedule.ConfirmationTag(state._transcript.Confirmed);
            if (!Bytes.Eq(confirmationTag, groupInfo.ConfirmationTag))
            {
                throw new MlsException("Confirmation failed to verify");
            }

            return state;
        }

        public GroupContext GroupContext()
        {
            return new GroupContext
            {
                GroupId = GroupId,
                Epoch = Epoch,
                TreeHash = Tree.RootHash(),
                ConfirmedTranscriptHash = _transcript.Confirmed,
                Extensions = Extensions
            };
        }

        /// <summary>Deep copy, including queued proposals.</summary>
        public MlsState Clone()
        {
            return new MlsState
            {
                GroupId = GroupId,
                Epoch = Epoch,
                Index = Index,
                Extensions = Extensions,
                Tree = Tree.Clone(),
                _treePriv = _treePriv.Clone(),
                _transcript = _transcript.Clone(),
                _keySchedule = _keySchedule,
                _identityPriv = _identityPriv,
                _pendingProposals = [.._pendingProposals]
            };
        }

        private MlsState Successor()
        {
            MlsState next = Clone();
            next._pendingProposals = [];
            return next;
        }

        public IEnumerable<LeafNode> Roster()
        {
            return Tree.Leaves().Select(l => l.leaf);
        }

        public byte[] Export(string label, byte[] context, int size)
        {
            return _keySchedule.Export(label, context, size);
        }

        public List<ExternalSender> ExternalSenders()
        {
            byte[]? data = Extensions.Find(ExtensionType.ExternalSenders);
            return data is null ? [] : new TlsReader(data).Vector(ExternalSender.Read);
        }

        private bool ValidateTree()
        {
            if (!Tree.ParentHashValid())
            {
                return false;
            }

            foreach ((uint i, LeafNode leaf) in Tree.Leaves())
            {
                bool bound = leaf.Source is LeafNodeSource.Commit or LeafNodeSource.Update;
                if (!leaf.Verify(bound ? GroupId : null, bound ? i : null))
                {
                    return false;
                }
            }

            List<LeafNode> leaves = Roster().ToList();
            HashSet<byte[]> encryptionKeys = new(leaves.Select(l => l.EncryptionKey), ByteArrayComparer.Instance);
            HashSet<byte[]> signatureKeys = new(leaves.Select(l => l.SignatureKey), ByteArrayComparer.Instance);
            if (encryptionKeys.Count != leaves.Count || signatureKeys.Count != leaves.Count)
            {
                return false;
            }

            HashSet<ushort> credentialTypes = [..leaves.Select(l => l.Credential.Type)];
            return leaves.All(l => l.VerifyExtensionSupport(Extensions) &&
                                   l.VerifyExtensionSupport(l.Extensions) &&
                                   credentialTypes.All(t => l.Capabilities.Credentials.Contains(t)));
        }

        /// <summary>Checks framing (group, epoch, membership tag) and the signature of a PublicMessage.</summary>
        public AuthenticatedContent Unwrap(MlsPublicMessage msg)
        {
            AuthenticatedContent ac = msg.Content;
            if (!Bytes.Eq(ac.Content.GroupId, GroupId))
            {
                throw new MlsException("PublicMessage not for this group");
            }

            if (ac.Content.Epoch != Epoch)
            {
                throw new MlsException("PublicMessage not for this epoch");
            }

            GroupContext context = GroupContext();
            if (ac.Content.Sender.Type == SenderType.Member)
            {
                byte[] expected = ac.MembershipMac(_keySchedule.MembershipKey, context);
                if (!Bytes.Eq(expected, msg.MembershipTag))
                {
                    throw new MlsException("Membership tag failed to verify");
                }
            }

            byte[] signatureKey = ac.Content.Sender.Type switch
            {
                SenderType.Member => (Tree.GetLeaf(ac.Content.Sender.Index) ??
                                      throw new MlsException("Signature from blank node")).SignatureKey,
                SenderType.External => ExternalSenders().ElementAtOrDefault((int)ac.Content.Sender.Index)
                                           ?.SignatureKey ??
                                       throw new MlsException("Unknown external sender"),
                SenderType.NewMemberProposal => ac.Content.Proposal?.Add?.LeafNode.SignatureKey ??
                                                throw new MlsException("Invalid new member proposal"),
                SenderType.NewMemberCommit => ac.Content.Commit?.Path?.LeafNode.SignatureKey ??
                                              throw new MlsException("Invalid new member commit"),
                _ => throw new MlsException("Invalid sender type")
            };

            if (!ac.Verify(signatureKey, context))
            {
                throw new MlsException("Message signature failed to verify");
            }

            return ac;
        }

        /// <summary>Queues a validated proposal for the next commit.</summary>
        public void CacheProposal(AuthenticatedContent ac)
        {
            if (ac.Content.ContentType != ContentType.Proposal)
            {
                throw new MlsException("Invalid content type");
            }

            byte[] proposalRef = Suite.ProposalRef(ac.Marshal());
            if (_pendingProposals.Any(p => Bytes.Eq(p.Ref, proposalRef)))
            {
                return;
            }

            uint? sender = ac.Content.Sender.Type == SenderType.Member ? ac.Content.Sender.Index : null;
            Proposal proposal = ac.Content.Proposal!;
            if (ac.Content.Sender.Type == SenderType.External &&
                proposal.Type is not (ProposalType.Add or ProposalType.Remove or ProposalType.Psk
                    or ProposalType.ReInit or ProposalType.GroupContextExtensions))
            {
                throw new MlsException("Invalid external proposal");
            }

            if (!ValidProposal(sender, proposal))
            {
                throw new MlsException("Invalid proposal");
            }

            _pendingProposals.Add(new CachedProposal { Ref = proposalRef, Proposal = proposal, Sender = sender });
        }

        private bool ValidLeafNode(LeafNode leaf, LeafNodeSource requiredSource, uint? index)
        {
            bool bound = requiredSource is LeafNodeSource.Commit or LeafNodeSource.Update;
            bool signatureValid = leaf.Verify(bound ? GroupId : null, bound ? index : null);
            bool mutualCredentialSupport = Tree.Leaves().All(l =>
                l.leaf.CredentialSupported(leaf.Credential) && leaf.CredentialSupported(l.leaf.Credential));
            return signatureValid && leaf.VerifyExtensionSupport(Extensions) && leaf.Source == requiredSource &&
                   mutualCredentialSupport && leaf.VerifyExtensionSupport(leaf.Extensions);
        }

        private bool ValidKeyPackage(KeyPackage kp)
        {
            return kp.CipherSuite == Suite.Id && kp.Verify() &&
                   ValidLeafNode(kp.LeafNode, LeafNodeSource.KeyPackage, null) &&
                   !Bytes.Eq(kp.InitKey, kp.LeafNode.EncryptionKey);
        }

        private bool ValidProposal(uint? sender, Proposal proposal)
        {
            switch (proposal.Type)
            {
                case ProposalType.Add:
                    return ValidKeyPackage(proposal.Add!);
                case ProposalType.Update:
                    return sender is { } s && Tree.GetLeaf(s) is not null &&
                           ValidLeafNode(proposal.Update!, LeafNodeSource.Update, s);
                case ProposalType.Remove:
                    return proposal.Removed < Tree.Size && Tree.HasLeaf(proposal.Removed) &&
                           proposal.Removed != Index;
                default:
                    return false;
            }
        }

        private bool ValidNormal(List<CachedProposal> proposals, uint commitSender)
        {
            if (proposals.Any(p => !ValidProposal(p.Sender, p.Proposal)))
            {
                return false;
            }

            if (proposals.Any(p => p.Proposal.Type == ProposalType.Update && p.Sender == commitSender))
            {
                return false;
            }

            if (proposals.Any(p => p.Proposal.Type == ProposalType.Remove && p.Proposal.Removed == commitSender))
            {
                return false;
            }

            HashSet<uint> updatedOrRemoved = [];
            foreach (CachedProposal p in proposals)
            {
                uint? target = p.Proposal.Type switch
                {
                    ProposalType.Update => p.Sender,
                    ProposalType.Remove => p.Proposal.Removed,
                    _ => null
                };
                if (target is { } t && !updatedOrRemoved.Add(t))
                {
                    return false;
                }
            }

            HashSet<byte[]> signatureKeys = new(ByteArrayComparer.Instance);
            HashSet<byte[]> encryptionKeys = new(ByteArrayComparer.Instance);
            foreach (CachedProposal p in proposals)
            {
                if (p.Proposal.Type == ProposalType.Add &&
                    !signatureKeys.Add(p.Proposal.Add!.LeafNode.SignatureKey))
                {
                    return false;
                }

                byte[]? encKey = p.Proposal.Type switch
                {
                    ProposalType.Add => p.Proposal.Add!.LeafNode.EncryptionKey,
                    ProposalType.Update => p.Proposal.Update!.EncryptionKey,
                    _ => null
                };
                if (encKey is not null && !encryptionKeys.Add(encKey))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool PathRequired(List<CachedProposal> proposals)
        {
            return proposals.Count == 0 || proposals.Any(p => p.Proposal.Type is ProposalType.Update or
                ProposalType.Remove or ProposalType.ExternalInit or ProposalType.GroupContextExtensions);
        }

        private List<CachedProposal> MustResolve(List<ProposalOrRef> ids, uint? senderIndex)
        {
            return ids.Select(id =>
            {
                if (id.Proposal is not null)
                {
                    return new CachedProposal { Proposal = id.Proposal, Sender = senderIndex };
                }

                return _pendingProposals.FirstOrDefault(p => Bytes.Eq(p.Ref, id.Reference)) ??
                       throw new MlsException("Unknown proposal reference");
            }).ToList();
        }

        /// <summary>Applies proposals in RFC order (update, remove, add); returns the joiners' leaf indices.</summary>
        private List<uint> Apply(List<CachedProposal> proposals)
        {
            foreach (CachedProposal p in proposals.Where(p => p.Proposal.Type == ProposalType.Update))
            {
                uint target = p.Sender ?? throw new MlsException("Update without target leaf");
                if (target == Index)
                {
                    throw new MlsException("Self-update with no cached secret");
                }

                Tree.UpdateLeaf(target, p.Proposal.Update!);
            }

            foreach (CachedProposal p in proposals.Where(p => p.Proposal.Type == ProposalType.Remove))
            {
                if (!Tree.HasLeaf(p.Proposal.Removed))
                {
                    throw new MlsException("Attempt to remove non-member");
                }

                Tree.BlankPath(p.Proposal.Removed);
            }

            List<uint> joiners = [];
            foreach (CachedProposal p in proposals.Where(p => p.Proposal.Type == ProposalType.Add))
            {
                joiners.Add(Tree.AddLeaf(p.Proposal.Add!.LeafNode));
            }

            if (proposals.Any(p => p.Proposal.Type is not (ProposalType.Update or ProposalType.Remove
                    or ProposalType.Add)))
            {
                throw new MlsException("Unsupported proposal type");
            }

            Tree.Truncate();
            _treePriv.Truncate(Tree.Size);
            return joiners;
        }

        private void UpdateEpochSecrets(byte[] commitSecret)
        {
            _keySchedule = _keySchedule.Next(commitSecret, GroupContext().Marshal());
        }

        private byte[] NextEpochContext()
        {
            return new GroupContext
            {
                GroupId = GroupId,
                Epoch = Epoch + 1,
                TreeHash = Tree.RootHash(),
                ConfirmedTranscriptHash = _transcript.Confirmed,
                Extensions = Extensions
            }.Marshal();
        }

        /// <summary>
        ///     Commits all queued proposals by reference. Returns the commit message, the Welcome for any
        ///     joiners (null if none), and the successor state to use if this commit is the one selected.
        /// </summary>
        public (MlsPublicMessage commit, Welcome? welcome, MlsState next) CommitPending(byte[] leafSecret)
        {
            Commit commit = new()
            {
                Proposals = _pendingProposals.Select(p => new ProposalOrRef { Reference = p.Ref }).ToList()
            };
            List<KeyPackage> joiners = _pendingProposals.Where(p => p.Proposal.Type == ProposalType.Add)
                .Select(p => p.Proposal.Add!).ToList();

            MlsState next = Successor();
            List<CachedProposal> proposals = MustResolve(commit.Proposals, Index);
            if (!ValidNormal(proposals, Index))
            {
                throw new MlsException("Invalid proposal list");
            }

            List<uint> joinerLocations = next.Apply(proposals);

            byte[] commitSecret = Suite.Zero;
            byte[]?[] pathSecrets = new byte[joinerLocations.Count][];
            if (PathRequired(proposals))
            {
                TreeKemPrivateKey newPriv = next.Tree.Update(next.Index, leafSecret, next.GroupId, _identityPriv);
                byte[] ctx = next.NextEpochContext();
                commit.Path = next.Tree.Encap(newPriv, ctx, joinerLocations);
                next._treePriv = newPriv;
                commitSecret = newPriv.UpdateSecret;
                for (int i = 0; i < joinerLocations.Count; i++)
                {
                    pathSecrets[i] = newPriv.SharedPathSecret(joinerLocations[i]);
                }
            }

            FramedContent content = new()
            {
                GroupId = GroupId,
                Epoch = Epoch,
                Sender = new Sender { Type = SenderType.Member, Index = Index },
                ContentType = ContentType.Commit,
                Commit = commit
            };
            AuthenticatedContent ac = AuthenticatedContent.Sign(content, _identityPriv, GroupContext());

            next._transcript.UpdateConfirmed(ac);
            next.Epoch++;
            next.UpdateEpochSecrets(commitSecret);

            byte[] confirmationTag = next._keySchedule.ConfirmationTag(next._transcript.Confirmed);
            ac.ConfirmationTag = confirmationTag;
            next._transcript.UpdateInterim(ac);

            byte[] membershipTag = ac.MembershipMac(_keySchedule.MembershipKey, GroupContext());
            MlsPublicMessage message = new() { Content = ac, MembershipTag = membershipTag };

            Welcome? welcome = null;
            if (joiners.Count > 0)
            {
                GroupInfo groupInfo = new()
                {
                    GroupContext = next.GroupContext(),
                    ConfirmationTag = confirmationTag
                };
                groupInfo.Extensions.Add(ExtensionType.RatchetTree, TlsWriter.Marshal(next.Tree.Write));
                groupInfo.Sign(next.Index, next._identityPriv);

                welcome = Welcome.Create(next._keySchedule.JoinerSecret, groupInfo,
                    joiners.Select((kp, i) => (kp, pathSecrets[i])));
            }

            return (message, welcome, next);
        }

        /// <summary>
        ///     Processes a commit. For our own commit, <paramref name="cachedState" /> must be the state produced
        ///     when the commit was created.
        /// </summary>
        public MlsState HandleCommit(AuthenticatedContent ac, MlsState? cachedState)
        {
            if (ac.Content.ContentType != ContentType.Commit)
            {
                throw new MlsException("Invalid content type");
            }

            if (ac.Content.Sender.Type != SenderType.Member)
            {
                throw new MlsException("Invalid commit sender type");
            }

            uint sender = ac.Content.Sender.Index;
            if (sender == Index)
            {
                if (cachedState is null)
                {
                    throw new MlsException("Handle own commits with caching");
                }

                if (!Bytes.Eq(cachedState.GroupId, GroupId) || cachedState.Epoch != Epoch + 1 ||
                    cachedState.Index != Index)
                {
                    throw new MlsException("Invalid successor state");
                }

                return cachedState;
            }

            Commit commit = ac.Content.Commit!;
            List<CachedProposal> proposals = MustResolve(commit.Proposals, sender);
            if (!ValidNormal(proposals, sender))
            {
                throw new MlsException("Invalid proposal list");
            }

            if (PathRequired(proposals) && commit.Path is null)
            {
                throw new MlsException("Path required but not present");
            }

            MlsState next = Successor();
            List<uint> joinerLocations = next.Apply(proposals);

            byte[] commitSecret = Suite.Zero;
            if (commit.Path is { } path)
            {
                if (!ValidLeafNode(path.LeafNode, LeafNodeSource.Commit, sender))
                {
                    throw new MlsException("Commit path has invalid leaf node");
                }

                if (!next.Tree.ParentHashValid(sender, path))
                {
                    throw new MlsException("Commit path has invalid parent hash");
                }

                next.Tree.Merge(sender, path);
                byte[] ctx = next.NextEpochContext();
                next._treePriv.Decap(sender, next.Tree, ctx, path, joinerLocations);
                commitSecret = next._treePriv.UpdateSecret;
            }

            next._transcript.UpdateConfirmed(ac);
            next._transcript.UpdateInterim(ac);
            next.Epoch++;
            next.UpdateEpochSecrets(commitSecret);

            byte[] confirmationTag = next._keySchedule.ConfirmationTag(next._transcript.Confirmed);
            if (!Bytes.Eq(confirmationTag, ac.ConfirmationTag))
            {
                throw new MlsException("Confirmation failed to verify");
            }

            return next;
        }
    }
}
