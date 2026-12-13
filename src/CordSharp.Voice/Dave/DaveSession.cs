using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CordSharp.Voice.Dave.Mls;

namespace CordSharp.Voice.Dave
{
    internal delegate void MLSFailureEventHandler(string? source, string? reason);

    /// <summary>
    ///     A DAVE MLS session for one voice channel, ported from libdave's <c>mls::Session</c>. It manages
    ///     the pending group, proposal queue, outbound commits and the established group state.
    /// </summary>
    internal sealed class DaveSession : IDisposable
    {
        /// <summary>
        ///     Recording hook for CordSharp.LiveTests: the session's freshly generated keys (label, bytes), so a recorded
        ///     MLS Welcome/Commit can be replayed offline. Null in normal use. These are throwaway per-call keys.
        /// </summary>
        internal static Action<string, byte[]> KeyObserver;

        private const string UserMediaKeyBaseLabel = "Discord Secure Frames v0";
        private const int MaxRetainedOutboundCommits = 16;

        private readonly object _lock = new();
        private readonly DaveLogger _log;
        private readonly List<(byte[] message, MlsState nextState)> _outboundCommits = [];
        private readonly List<(AuthenticatedContent content, byte[] reference)> _proposalQueue = [];

        private MlsState? _currentState;
        private ExternalSender? _externalSender;
        private byte[] _groupId = [];
        private HpkePrivateKey? _joinInitPrivateKey;
        private KeyPackage? _joinKeyPackage;

        internal DaveSession(DaveLogger log)
        {
            _log = log;
        }
        private MlsState? _pendingGroupState;
        private HashSet<ulong> _recognizedUserIds = [];
        private Dictionary<ulong, byte[]> _roster = [];
        private HpkePrivateKey? _selfHpkePrivateKey;
        private LeafNode? _selfLeafNode;
        private SignaturePrivateKey? _selfSigPrivateKey;
        private ulong _selfUserId;
        private MlsState? _stateWithProposals;

        public ushort ProtocolVersion
        {
            get
            {
                lock (_lock)
                {
                    return field;
                }
            }
            set
            {
                lock (_lock)
                {
                    field = value;
                }
            }
        } = DaveProtocol.DisabledProtocolVersion;

        public void Dispose()
        {
            lock (_lock)
            {
                Reset();
            }
        }

        public event MLSFailureEventHandler? OnMLSFailure;

        private void TrackMlsError(string reason, [System.Runtime.CompilerServices.CallerMemberName] string source = "")
        {
            OnMLSFailure?.Invoke(source, reason);
        }

        private static byte[] BigEndian(ulong value)
        {
            byte[] b = new byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(b, value);
            return b;
        }

        private static ulong FromBigEndian(byte[] buffer)
        {
            ulong value = 0;
            if (buffer.Length <= 8)
            {
                foreach (byte b in buffer)
                {
                    value = (value << 8) | b;
                }
            }

            return value;
        }

        public void Initialize(ushort protocolVersion, ulong groupId, ulong selfUserId)
        {
            lock (_lock)
            {
                Reset();

                _selfUserId = selfUserId;
                _log.Log(LoggingSeverity.Info,
                    $"Initializing MLS session with protocol version {protocolVersion} and group ID {groupId}");
                ProtocolVersion = protocolVersion;
                _groupId = BigEndian(groupId);

                InitLeafNode(selfUserId);

                if (_externalSender is not null)
                {
                    CreatePendingGroup();
                }
                else
                {
                    _log.Log(LoggingSeverity.Info, "Waiting for external sender to create a pending group");
                }
            }
        }

        public void Reset()
        {
            lock (_lock)
            {
                _log.Log(LoggingSeverity.Info, "Resetting MLS session");
                ClearPendingState();
                _currentState = null;
                ProtocolVersion = DaveProtocol.DisabledProtocolVersion;
                _groupId = [];
            }
        }

        public byte[] GetLastEpochAuthenticator()
        {
            lock (_lock)
            {
                if (_currentState is null)
                {
                    _log.Log(LoggingSeverity.Error, "Cannot get epoch authenticator without an established MLS group");
                    return [];
                }

                return _currentState.EpochAuthenticator;
            }
        }

        public void SetExternalSender(ReadOnlyMemory<byte> marshalledExternalSender)
        {
            lock (_lock)
            {
                try
                {
                    if (_currentState is not null)
                    {
                        throw new MlsException("Cannot set external sender after joining/creating an MLS group");
                    }

                    _log.Log(LoggingSeverity.Info, "Unmarshalling MLS external sender");
                    ExternalSender sender = ExternalSender.Read(new TlsReader(marshalledExternalSender.ToArray()));

                    if (_pendingGroupState is not null && _externalSender is not null && _externalSender.SameAs(sender))
                    {
                        _log.Log(LoggingSeverity.Info, "External sender unchanged, keeping pending MLS group");
                        return;
                    }

                    _externalSender = sender;

                    if (_groupId.Length != 0)
                    {
                        CreatePendingGroup();
                    }
                    else
                    {
                        _log.Log(LoggingSeverity.Info, "Waiting for group ID to create a pending group");
                    }
                }
                catch (Exception e)
                {
                    _log.Log(LoggingSeverity.Error, $"Failed to unmarshal external sender: {e.Message}");
                    TrackMlsError(e.Message);
                }
            }
        }

        /// <summary>
        ///     Processes an MLS proposals message (op 27). Returns the commit (and welcome, if anyone was added)
        ///     to send back as op 28, or null if there is nothing to commit or the proposals were rejected.
        /// </summary>
        public byte[]? ProcessProposals(ReadOnlyMemory<byte> proposals, ICollection<ulong> recognizedUserIds)
        {
            lock (_lock)
            {
                _recognizedUserIds = [..recognizedUserIds];
                try
                {
                    return ProcessProposalsCore(proposals.ToArray());
                }
                catch (Exception e)
                {
                    _log.Log(LoggingSeverity.Error, $"Failed to parse MLS proposals: {e.Message}");
                    TrackMlsError(e.Message);
                    return null;
                }
            }
        }

        private byte[]? ProcessProposalsCore(byte[] proposals)
        {
            MlsState? baseState = _pendingGroupState ?? _currentState;
            if (baseState is null)
            {
                _log.Log(LoggingSeverity.Error,
                    "Cannot process proposals without any pending or established MLS group state");
                TrackMlsError("Got proposal without MLS state");
                return null;
            }

            _log.Log(LoggingSeverity.Info, $"Processing MLS proposals message of {proposals.Length} bytes");

            TlsReader reader = new(proposals);
            bool isRevoke = reader.Bool();
            _log.Log(LoggingSeverity.Info, $"Revoking: {isRevoke}");

            // work on copies so that a refused batch leaves the queued state untouched
            List<(AuthenticatedContent content, byte[] reference)> nextQueue = [.._proposalQueue];
            MlsState nextState;

            if (isRevoke)
            {
                List<byte[]> refs = reader.Vector(r => r.Opaque());
                nextState = baseState.Clone();

                int revokedCount = 0;
                for (int i = 0; i < nextQueue.Count;)
                {
                    if (refs.Any(r => Bytes.Eq(r, nextQueue[i].reference)))
                    {
                        revokedCount++;
                        nextQueue.RemoveAt(i);
                    }
                    else
                    {
                        nextState.CacheProposal(nextQueue[i].content);
                        i++;
                    }
                }

                // queued refs are unique, so a short count means a revoked ref is unknown or repeated
                if (revokedCount != refs.Count)
                {
                    _log.Log(LoggingSeverity.Error, "Cannot revoke unrecognized or repeated proposal ref");
                    TrackMlsError("Unrecognized proposal revocation");
                    return null;
                }
            }
            else
            {
                List<MlsPublicMessage> messages = reader.Vector(MlsPublicMessage.Read);
                nextState = (_stateWithProposals ?? baseState).Clone();

                foreach (MlsPublicMessage message in messages)
                {
                    AuthenticatedContent validated = nextState.Unwrap(message);
                    byte[] reference = Suite.ProposalRef(validated.Marshal());

                    // mlspp ignores a ref it has already cached, so the queue must not hold one twice
                    if (nextQueue.Any(q => Bytes.Eq(q.reference, reference)))
                    {
                        _log.Log(LoggingSeverity.Error, "Duplicate MLS proposal ref");
                        TrackMlsError("Duplicate proposal ref");
                        return null;
                    }

                    if (!ValidateProposalMessage(validated, nextState))
                    {
                        return null;
                    }

                    nextState.CacheProposal(validated);
                    nextQueue.Add((validated, reference));
                }
            }

            if (!nextQueue.All(q => ValidateProposalMessage(q.content, nextState)))
            {
                return null;
            }

            if (nextQueue.Count == 0)
            {
                _log.Log(LoggingSeverity.Info, "No queued MLS proposals to commit");
                _stateWithProposals = nextState;
                ReplaceQueue(nextQueue);
                return null;
            }

            (MlsPublicMessage commit, Welcome? welcome, MlsState newState) =
                nextState.CommitPending(Suite.RandomBytes(Suite.SecretSize));

            _log.Log(LoggingSeverity.Info, "Prepared commit/welcome/next state for MLS group from received proposals");

            byte[] commitBytes = commit.Marshal();
            byte[] output = TlsWriter.Marshal(w =>
            {
                w.Raw(commitBytes);
                // if there were any add proposals in this commit, then we also include the welcome message
                if (welcome is not null && welcome.Secrets.Count > 0)
                {
                    welcome.Write(w);
                }
            });

            _stateWithProposals = nextState;
            ReplaceQueue(nextQueue);

            // the voice gateway may select any commit we produced this epoch, not only the latest
            if (_outboundCommits.Count >= MaxRetainedOutboundCommits)
            {
                _outboundCommits.RemoveAt(0);
            }

            _outboundCommits.Add((commitBytes, newState));
            return output;
        }

        private void ReplaceQueue(List<(AuthenticatedContent content, byte[] reference)> queue)
        {
            _proposalQueue.Clear();
            _proposalQueue.AddRange(queue);
        }

        private bool IsRecognizedUserId(Credential credential)
        {
            if (credential.Type != CredentialType.Basic)
            {
                _log.Log(LoggingSeverity.Error, "Attempted to verify credential of unexpected type");
                return false;
            }

            ulong uid = FromBigEndian(credential.Identity);
            if (uid != _selfUserId && !_recognizedUserIds.Contains(uid))
            {
                _log.Log(LoggingSeverity.Error, $"Attempted to verify credential for unrecognized user ID: {uid}");
                return false;
            }

            return true;
        }

        private bool ValidateProposalMessage(AuthenticatedContent message, MlsState targetState)
        {
            if (message.WireFormat != WireFormat.PublicMessage)
            {
                _log.Log(LoggingSeverity.Error, "MLS proposal message must be PublicMessage");
                TrackMlsError("Invalid proposal wire format");
                return false;
            }

            if (message.Content.Epoch != targetState.Epoch)
            {
                _log.Log(LoggingSeverity.Error,
                    $"MLS proposal message must be for current epoch ({message.Content.Epoch} != {targetState.Epoch})");
                TrackMlsError("Proposal epoch mismatch");
                return false;
            }

            if (message.Content.ContentType != ContentType.Proposal)
            {
                _log.Log(LoggingSeverity.Error, "ProcessProposals called with non-proposal message");
                TrackMlsError("Unexpected message type");
                return false;
            }

            if (message.Content.Sender.Type != SenderType.External)
            {
                _log.Log(LoggingSeverity.Error, "MLS proposal must be from external sender");
                TrackMlsError("Unexpected proposal sender type");
                return false;
            }

            Proposal proposal = message.Content.Proposal!;
            switch (proposal.Type)
            {
                case ProposalType.Add:
                    if (!IsRecognizedUserId(proposal.Add!.LeafNode.Credential))
                    {
                        _log.Log(LoggingSeverity.Error, "MLS add proposal must be for recognized user");
                        TrackMlsError("Unexpected user ID in add proposal");
                        return false;
                    }

                    break;
                case ProposalType.Remove:
                    // Remove proposals are always allowed (the MLS state validates the target)
                    break;
                default:
                    _log.Log(LoggingSeverity.Error, "MLS proposal must be add or remove");
                    TrackMlsError("Unexpected proposal type");
                    return false;
            }

            return true;
        }

        /// <summary>Processes an announced commit (op 29).</summary>
        public DaveCommitResult ProcessCommit(ReadOnlyMemory<byte> commit)
        {
            lock (_lock)
            {
                try
                {
                    return ProcessCommitCore(commit.ToArray());
                }
                catch (Exception e)
                {
                    _log.Log(LoggingSeverity.Error, $"Failed to process MLS commit: {e.Message}");
                    TrackMlsError(e.Message);
                    return DaveCommitResult.Failed();
                }
            }
        }

        private DaveCommitResult ProcessCommitCore(byte[] commit)
        {
            _log.Log(LoggingSeverity.Info, $"Processing MLS commit of {commit.Length} bytes");

            if (_stateWithProposals is null)
            {
                if (_currentState is null)
                {
                    // Avoid treating this as a failure and requesting a reset, potentially causing thrashing,
                    // if an in-flight commit comes in while we're resetting.
                    _log.Log(LoggingSeverity.Error, "ProcessCommit called without state");
                    TrackMlsError("Received commit without state");
                    return DaveCommitResult.Ignored();
                }

                throw new MlsException("ProcessCommit called without queued proposals");
            }

            MlsPublicMessage commitMessage = MlsPublicMessage.Read(new TlsReader(commit));
            byte[] commitBytes = commitMessage.Marshal();

            int outboundIndex = _outboundCommits.FindIndex(o => Bytes.Eq(o.message, commitBytes));
            bool isOutboundCommit = outboundIndex >= 0;
            if (_currentState is null && !isOutboundCommit)
            {
                throw new MlsException("Unexpected commit before welcome");
            }

            if (!Bytes.Eq(commitMessage.Content.Content.GroupId, _groupId))
            {
                throw new MlsException("MLS commit message was for unexpected group");
            }

            AuthenticatedContent validated = _stateWithProposals.Unwrap(commitMessage);

            if (validated.WireFormat != WireFormat.PublicMessage)
            {
                throw new MlsException("Invalid commit wire format");
            }

            if (validated.Content.Epoch != _stateWithProposals.Epoch)
            {
                throw new MlsException("Commit epoch mismatch");
            }

            if (validated.Content.ContentType != ContentType.Commit)
            {
                throw new MlsException("Unexpected message type");
            }

            if (validated.Content.Sender.Type != SenderType.Member)
            {
                throw new MlsException("Unexpected commit sender type");
            }

            List<byte[]> committedRefs = [];
            foreach (ProposalOrRef proposalOrRef in validated.Content.Commit!.Proposals)
            {
                committedRefs.Add(proposalOrRef.Reference ?? throw new MlsException("Unexpected non-ref proposal"));
            }

            HashSet<byte[]> committedSet = new(committedRefs, ByteArrayComparer.Instance);
            if (committedSet.Count != committedRefs.Count)
            {
                throw new MlsException("Commit references a proposal more than once");
            }

            HashSet<byte[]> queuedSet = new(_proposalQueue.Select(q => q.reference), ByteArrayComparer.Instance);
            if (queuedSet.Count != _proposalQueue.Count)
            {
                throw new MlsException("Queued proposals contain a duplicate ref");
            }

            if (!committedSet.SetEquals(queuedSet))
            {
                throw new MlsException("Commit does not cover queued proposals");
            }

            // with coverage checked, the queued proposals are exactly what this commit applies
            if (!_proposalQueue.All(q => ValidateProposalMessage(q.content, _stateWithProposals)))
            {
                throw new MlsException("Commit includes invalid queued proposal");
            }

            // only supply a cached state for the exact commit it was prepared for
            MlsState? cachedState = null;
            if (isOutboundCommit)
            {
                if (outboundIndex != _outboundCommits.Count - 1)
                {
                    _log.Log(LoggingSeverity.Info,
                        $"Commit matches an earlier one of the {_outboundCommits.Count} outbound commits retained for this epoch");
                }

                cachedState = _outboundCommits[outboundIndex].nextState;
            }

            MlsState newState = _stateWithProposals.HandleCommit(validated, cachedState);

            uint committer = validated.Content.Sender.Index;
            LeafNode? before = _stateWithProposals.Tree.GetLeaf(committer);
            LeafNode? after = newState.Tree.GetLeaf(committer);
            if (before is null || after is null || !before.Credential.SameAs(after.Credential))
            {
                throw new MlsException("Commit changes committer credential");
            }

            _log.Log(LoggingSeverity.Info,
                $"Successfully processed MLS commit, updating state; our leaf index is {newState.Index}; current epoch is {newState.Epoch}");

            Dictionary<ulong, byte[]> changes = ReplaceState(newState);
            ClearPendingState();
            return DaveCommitResult.Succeeded(changes);
        }

        /// <summary>Processes a welcome (op 30). Returns a failed result if the welcome could not be used.</summary>
        public DaveWelcomeResult ProcessWelcome(ReadOnlyMemory<byte> welcome, ICollection<ulong> recognizedUserIds)
        {
            lock (_lock)
            {
                _recognizedUserIds = [..recognizedUserIds];
                try
                {
                    return ProcessWelcomeCore(welcome.ToArray());
                }
                catch (Exception e)
                {
                    _log.Log(LoggingSeverity.Error, $"Failed to create group state from MLS welcome: {e.Message}");
                    TrackMlsError(e.Message);
                    return DaveWelcomeResult.Failed();
                }
            }
        }

        private DaveWelcomeResult ProcessWelcomeCore(byte[] welcome)
        {
            if (_joinKeyPackage is null)
            {
                throw new MlsException("Missing join key package");
            }

            if (_joinInitPrivateKey is null)
            {
                throw new MlsException("Missing join init private key");
            }

            if (_selfSigPrivateKey is null)
            {
                throw new MlsException("Missing self-sig private key");
            }

            if (_selfHpkePrivateKey is null)
            {
                throw new MlsException("Missing self-HPKE private key");
            }

            if (_externalSender is null)
            {
                throw new MlsException("Missing external sender");
            }

            if (_currentState is not null)
            {
                throw new MlsException("Already joined/created group");
            }

            _log.Log(LoggingSeverity.Info, $"Processing MLS welcome of {welcome.Length} bytes");

            Welcome unmarshalled = Welcome.Read(new TlsReader(welcome));
            MlsState newState = MlsState.Join(_joinInitPrivateKey, _selfHpkePrivateKey, _selfSigPrivateKey,
                _joinKeyPackage, unmarshalled);

            if (!VerifyWelcomeState(newState))
            {
                _log.Log(LoggingSeverity.Error, "Group received in MLS welcome is not valid");
                return DaveWelcomeResult.Failed();
            }

            _log.Log(LoggingSeverity.Info,
                $"Successfully welcomed to MLS Group, our leaf index is {newState.Index}; current epoch is {newState.Epoch}");

            Dictionary<ulong, byte[]> changes = ReplaceState(newState);
            ClearPendingState();
            return DaveWelcomeResult.Succeeded(changes);
        }

        private Dictionary<ulong, byte[]> ReplaceState(MlsState state)
        {
            Dictionary<ulong, byte[]> newRoster = [];
            foreach (LeafNode node in state.Roster())
            {
                if (node.Credential.Type != CredentialType.Basic)
                {
                    throw new MlsException("Unexpected credential type in roster");
                }

                if (!newRoster.TryAdd(FromBigEndian(node.Credential.Identity), node.SignatureKey))
                {
                    throw new MlsException("Duplicate identity in roster");
                }
            }

            // added or changed members carry their key, removed members map to an empty key
            Dictionary<ulong, byte[]> changes = [];
            foreach ((ulong id, byte[] key) in newRoster)
            {
                if (!_roster.TryGetValue(id, out byte[]? old) || !Bytes.Eq(old, key))
                {
                    changes[id] = key;
                }
            }

            foreach (ulong id in _roster.Keys.Where(id => !newRoster.ContainsKey(id)))
            {
                changes.TryAdd(id, []);
            }

            _roster = newRoster;
            _currentState = state;
            return changes;
        }

        private bool VerifyWelcomeState(MlsState state)
        {
            if (_externalSender is null)
            {
                _log.Log(LoggingSeverity.Error, "Cannot verify MLS welcome without an external sender");
                TrackMlsError("Missing external sender when processing Welcome");
                return false;
            }

            if (!Bytes.Eq(state.GroupId, _groupId))
            {
                _log.Log(LoggingSeverity.Error, "Unexpected group ID in MLS welcome");
                TrackMlsError("Unexpected group ID in Welcome");
                return false;
            }

            if (state.Extensions.Find(ExtensionType.ExternalSenders) is null)
            {
                _log.Log(LoggingSeverity.Error, "MLS welcome missing external senders extension");
                TrackMlsError("Welcome message missing external sender extension");
                return false;
            }

            List<ExternalSender> senders = state.ExternalSenders();
            if (senders.Count != 1)
            {
                _log.Log(LoggingSeverity.Error,
                    $"MLS welcome lists unexpected number of external senders: {senders.Count}");
                TrackMlsError("Welcome message lists unexpected external sender count");
                return false;
            }

            if (!senders[0].SameAs(_externalSender))
            {
                _log.Log(LoggingSeverity.Error, "MLS welcome lists unexpected external sender");
                TrackMlsError("Welcome message lists unexpected external sender");
                return false;
            }

            foreach (LeafNode leaf in state.Roster())
            {
                if (!IsRecognizedUserId(leaf.Credential))
                {
                    _log.Log(LoggingSeverity.Error, "MLS welcome lists unrecognized user ID");
                    TrackMlsError("Welcome message lists unrecognized user ID");
                    return false;
                }
            }

            return true;
        }

        private static Capabilities LeafNodeCapabilities()
        {
            return new Capabilities
            {
                Versions = [1],
                CipherSuites = [Suite.Id],
                Extensions = [],
                Proposals = [],
                Credentials = [CredentialType.Basic]
            };
        }

        private void InitLeafNode(ulong selfUserId)
        {
            try
            {
                // Init can run more than once per session; never reuse a key from an earlier Init
                _selfSigPrivateKey = SignaturePrivateKey.Generate();
                _selfHpkePrivateKey = HpkePrivateKey.Generate();
                KeyObserver?.Invoke("self_signature_private", _selfSigPrivateKey.ExportPrivateScalar());
                KeyObserver?.Invoke("self_signature_public", _selfSigPrivateKey.PublicKey);
                KeyObserver?.Invoke("self_hpke_private", _selfHpkePrivateKey.Data);
                KeyObserver?.Invoke("self_hpke_public", _selfHpkePrivateKey.PublicKey);

                LeafNode leaf = new()
                {
                    EncryptionKey = _selfHpkePrivateKey.PublicKey,
                    SignatureKey = _selfSigPrivateKey.PublicKey,
                    Credential = Credential.Basic(BigEndian(selfUserId)),
                    Capabilities = LeafNodeCapabilities(),
                    Source = LeafNodeSource.KeyPackage,
                    NotBefore = 0,
                    NotAfter = ulong.MaxValue
                };
                leaf.Sign(_selfSigPrivateKey, null, null);
                _selfLeafNode = leaf;

                _log.Log(LoggingSeverity.Info, "Created MLS leaf node");
            }
            catch (Exception e)
            {
                _log.Log(LoggingSeverity.Info, $"Failed to initialize MLS leaf node: {e.Message}");
                TrackMlsError(e.Message);
            }
        }

        private void ResetJoinKeyPackage()
        {
            try
            {
                if (_selfLeafNode is null || _selfSigPrivateKey is null)
                {
                    throw new MlsException("Missing leaf node");
                }

                _joinInitPrivateKey = HpkePrivateKey.Generate();
                KeyObserver?.Invoke("join_init_private", _joinInitPrivateKey.Data);
                KeyObserver?.Invoke("join_init_public", _joinInitPrivateKey.PublicKey);
                KeyPackage kp = new()
                {
                    InitKey = _joinInitPrivateKey.PublicKey,
                    LeafNode = _selfLeafNode,
                    Extensions = new ExtensionList()
                };
                kp.Sign(_selfSigPrivateKey);
                _joinKeyPackage = kp;

                _log.Log(LoggingSeverity.Info, "Generated key package");
            }
            catch (Exception e)
            {
                _log.Log(LoggingSeverity.Error, $"Failed to initialize join key package: {e.Message}");
                TrackMlsError(e.Message);
            }
        }

        private void CreatePendingGroup()
        {
            try
            {
                _pendingGroupState = null;
                ClearNextEpochState();

                if (_groupId.Length == 0)
                {
                    _log.Log(LoggingSeverity.Error, "Cannot create MLS group without a group ID");
                    return;
                }

                if (_externalSender is null)
                {
                    _log.Log(LoggingSeverity.Error, "Cannot create MLS group without ExternalSender");
                    return;
                }

                if (_selfLeafNode is null || _selfHpkePrivateKey is null || _selfSigPrivateKey is null)
                {
                    _log.Log(LoggingSeverity.Error, "Cannot create MLS group without self leaf node");
                    return;
                }

                _log.Log(LoggingSeverity.Info, "Creating a pending MLS group");

                ExtensionList extensions = new();
                extensions.Add(ExtensionType.ExternalSenders,
                    TlsWriter.Marshal(w => w.Vector([_externalSender], (x, s) => s.Write(x))));

                _pendingGroupState = MlsState.Create(_groupId, _selfHpkePrivateKey, _selfSigPrivateKey,
                    _selfLeafNode, extensions);

                _log.Log(LoggingSeverity.Info, "Created a pending MLS group");
            }
            catch (Exception e)
            {
                _log.Log(LoggingSeverity.Error, $"Failed to create MLS group: {e.Message}");
                TrackMlsError(e.Message);
            }
        }

        /// <summary>Creates a fresh key package (key packages are single-use) and returns it serialized.</summary>
        public byte[] GetMarshalledKeyPackage()
        {
            lock (_lock)
            {
                ResetJoinKeyPackage();
                if (_joinKeyPackage is null)
                {
                    _log.Log(LoggingSeverity.Error, "Cannot marshal an uninitialized key package");
                    return [];
                }

                return _joinKeyPackage.Marshal();
            }
        }

        /// <summary>The media key ratchet for a user in the current epoch, or null without an established group.</summary>
        public DaveKeyRatchet? GetKeyRatchet(ulong userId)
        {
            lock (_lock)
            {
                if (_currentState is null)
                {
                    _log.Log(LoggingSeverity.Info, "Cannot get key ratchet without an established MLS group");
                    return null;
                }

                byte[] userIdBytes = new byte[8];
                BinaryPrimitives.WriteUInt64LittleEndian(userIdBytes, userId);

                byte[] baseSecret = _currentState.Export(UserMediaKeyBaseLabel, userIdBytes, FrameConstants.KeyBytes);
                return new DaveKeyRatchet(baseSecret, _log);
            }
        }

        /// <summary>
        ///     Computes the pairwise verification fingerprint with another member (scrypt over both members'
        ///     versioned signature keys and user ids).
        /// </summary>
        public Task<ReadOnlyMemory<byte>> GetPairwiseFingerprintAsync(
            ulong userId,
            ushort? protocolVersion = null,
            CancellationToken token = default
        )
        {
            byte[] data;
            lock (_lock)
            {
                if (_currentState is null || _selfSigPrivateKey is null)
                {
                    throw new InvalidOperationException("No established MLS group");
                }

                if (!_roster.TryGetValue(userId, out byte[]? remoteKey))
                {
                    throw new InvalidOperationException($"Unknown user ID: {userId}");
                }

                ushort version = protocolVersion ?? ProtocolVersion;
                byte[] remote = TlsWriter.Marshal(w =>
                {
                    w.U16(version);
                    w.Raw(remoteKey);
                    w.U64(userId);
                });
                byte[] self = TlsWriter.Marshal(w =>
                {
                    w.U16(version);
                    w.Raw(_selfSigPrivateKey.PublicKey);
                    w.U64(_selfUserId);
                });

                data = Bytes.Compare(remote, self) <= 0 ? Bytes.Concat(remote, self) : Bytes.Concat(self, remote);
            }

            return Task.Run(() =>
            {
                byte[] salt = [0x24, 0xca, 0xb1, 0x7a, 0x7a, 0xf8, 0xec, 0x2b, 0x82, 0xb4, 0x12, 0xb9, 0x2d, 0xab, 0x19, 0x2e];
                return (ReadOnlyMemory<byte>)Scrypt.DeriveKey(data, salt, 16384, 8, 2, 64);
            }, token);
        }

        private void ClearPendingState()
        {
            _pendingGroupState = null;
            _joinInitPrivateKey = null;
            _joinKeyPackage = null;
            _selfHpkePrivateKey = null;
            _selfLeafNode = null;
            ClearNextEpochState();
        }

        private void ClearNextEpochState()
        {
            _outboundCommits.Clear();
            _stateWithProposals = null;
            _proposalQueue.Clear();
        }
    }
}
