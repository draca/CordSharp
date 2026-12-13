using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using CordSharp;
using CordSharp.Voice.Gateway;
using CordSharp.Voice;
using CordSharp.Logging;

namespace CordSharp.Voice.Dave
{
    internal sealed class DaveSessionManager : IDisposable
    {
        private readonly DiscordGateway _client;

        private readonly ConcurrentDictionary<ulong, DaveDecryptor> _decryptors;

        private readonly IDiscordLogger _logger;
        private readonly ConcurrentDictionary<ushort, ushort> _preparedTransitions;

        private readonly DaveSession _session;
        private readonly ulong channelId;

        public ulong SelfUserId;

        public DaveSessionManager(DiscordGateway client, ulong SelfUserId, ulong channelId, IDiscordLogger logger)
        {
            _client = client;
            _decryptors = [];
            _preparedTransitions = [];
            _session = DaveProtocol.CreateSession(logger);
            Encryptor = DaveProtocol.CreateEncryptor(logger);
            this.SelfUserId = SelfUserId;
            this.channelId = channelId;

            _logger = logger;

            /*
             *
             * When the client connects to an empty voice channel, no protocol transition occurs, leaving the encryptor
             * without a ratchet. This causes the encrypt method to fail.
             *
             * By setting passthrough mode to 'true' before doing any protocol operations ensures that we don't try to
             * encrypt anything before we've set up all the cogs.
             */
            Encryptor.IsInPassthroughMode = true;

            _session.OnMLSFailure += (source, reason) =>
            {
                try
                {
                    _ = logger.WriteLog($"MLS Failure: {source} -> {reason}", LogLevel.Debug);
                    MLSFailure?.Invoke(this, EventArgs.Empty);
                }
                catch
                {
                    // ignored
                }
            };
        }

        public ushort MaxProtocolVersion => DaveProtocol.MaxSupportedProtocolVersion;

        public bool IsDisabled => _session.ProtocolVersion is DaveProtocol.DisabledProtocolVersion;

        public DaveEncryptor Encryptor { get; }

        public void Dispose()
        {
            foreach ((ulong _, DaveDecryptor? decryptor) in _decryptors)
            {
                decryptor.Dispose();
            }

            Encryptor.Dispose();
            _session.Dispose();
        }

        private event EventHandler<EventArgs> DaveReady;

        private event EventHandler<EventArgs> MLSFailure;

        public void RegisterDaveReadyHandler(EventHandler<EventArgs> handler)
        {
            DaveReady += handler;
        }

        public void RegisterMLSFailureHandler(EventHandler<EventArgs> handler)
        {
            MLSFailure += handler;
        }


        public void GetOrCreateDecryptors(ulong[] userIds)
        {
            foreach (ulong userId in userIds)
            {
                GetOrCreateDecryptor(userId);
            }
        }

        public DaveDecryptor GetOrCreateDecryptor(ulong userId)
        {
            DaveDecryptor? decryptor = _decryptors.GetOrAdd(
                userId,
                _ => DaveProtocol.CreateDecryptor(_logger)
            );

            /*
             * ensure the decryptor is configured correctly for the sessions state, this deals with updating the passthrough
             * mode and the decryptors key ratchet.
             */
            decryptor.PrepareTransition(_session, userId, _session.ProtocolVersion);

            return decryptor;
        }

        /// <summary>The user's decryptor without reconfiguring it. For the per-packet receive path.</summary>
        public bool TryGetDecryptor(ulong userId, out DaveDecryptor decryptor)
        {
            return _decryptors.TryGetValue(userId, out decryptor);
        }

        public void AssignSsrc(uint ssrc)
        {
            Encryptor.AssignSsrcToCodec(ssrc, Codec.Opus);
        }

        public bool RemoveUser(ulong id)
        {
            if (_decryptors.TryRemove(id, out DaveDecryptor? decryptor))
            {
                decryptor.Dispose();
                return true;
            }

            return false;
        }

        public void OnBinaryMessage(VoicePacket message)
        {
            int? seq = message.seq;
            VoiceOpCode opCode = message.op;
            byte[]? data = message.bytes;

            _ = _logger.WriteLog($"Received Binary {opCode} | {data.Length} bytes, sequence #{seq}", LogLevel.Debug);

            switch (opCode)
            {
                case VoiceOpCode.DAVE_MLS_External_Sender:
                    OnMLSExternalSender(data);
                    break;
                case VoiceOpCode.DAVE_MLS_Proposals:
                    OnDaveMLSProposals(data);
                    break;
                case VoiceOpCode.DAVE_MLS_Announce_Commit_Transition:
                    OnDaveMLSAnnounceCommitTransaction(
                        BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan()[..2]),
                        data[2..]
                    );
                    break;
                case VoiceOpCode.DAVE_MLS_Welcome:
                    OnMLSWelcome(
                        BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan()[..2]),
                        data[2..]
                    );
                    break;
                default:
                    _ = _logger.WriteLog(
                        $"Unknown op code {opCode}", LogLevel.Warning
                    );
                    return;
            }
        }

        private void OnMLSWelcome(
            ushort transitionId,
            ReadOnlyMemory<byte> payload
        )
        {
            using DaveWelcomeResult welcomeResult = _session.ProcessWelcome(payload, _decryptors.Keys);

            if (welcomeResult.IsNull)
            {
                SendMLSInvalidCommitWelcomeAsync(transitionId);
                HandleDaveProtocolInit(_session.ProtocolVersion);
            }
            else
            {
                PrepareProtocolTransition(transitionId, _session.ProtocolVersion);
            }
        }

        private void OnMLSExternalSender(ReadOnlyMemory<byte> payload)
        {
            _ = _logger.WriteLog("Handling external sender package", LogLevel.Debug);

            _session.SetExternalSender(payload);

            // Alone in the call there is nobody to build a group with: Discord sends no proposals until a second
            // member joins, so no transition (and no DaveReady) would ever come. Media goes out in passthrough until
            // then (nobody receives it); the first transition switches the encryptor on. Op 11 may still announce
            // users after this, which only means ready came a moment early, the same as if they joined later.
            if (_decryptors.Keys.All(id => id == SelfUserId))
            {
                _ = _logger.WriteLog("DAVE: alone in the call, ready in passthrough until another member joins",
                    LogLevel.Debug);
                DaveReady?.Invoke(this, EventArgs.Empty);
            }
        }

        private void OnDaveMLSProposals(ReadOnlyMemory<byte> payload)
        {
            _ = _logger.WriteLog(
                $"Processing MLS proposal; our users: [{string.Join(", ", _decryptors.Keys)}]", LogLevel.Debug
            );

            byte[]? result = _session.ProcessProposals(
                payload,
                _decryptors.Keys
            );

            _ = _logger.WriteLog($"Processed dave MLS proposals, has data?: {result is { Length: > 0 }}",
                LogLevel.Debug);

            if (result is { Length: > 0 })
            {
                SendMLSCommitWelcomeAsync(result);
            }
        }

        private void OnDaveMLSAnnounceCommitTransaction(ushort transitionId, ReadOnlyMemory<byte> payload)
        {
            if (payload.IsEmpty)
            {
                _ = _logger.WriteLog(
                    $"Payload for commit was empty; transaction id: {transitionId}, getting new key package...",
                    LogLevel.Debug
                );

                SendMLSInvalidCommitWelcomeAsync(transitionId);
                HandleDaveProtocolInit(_session.ProtocolVersion);

                return;
            }

            using DaveCommitResult commit = _session.ProcessCommit(payload);

            if (commit.IsIgnored)
            {
                bool wasRemoved = _preparedTransitions.TryRemove(transitionId, out _);
                _ = _logger.WriteLog(
                    $"Commit result ignored, transaction id: {transitionId}, was prepared and removed? {wasRemoved}",
                    LogLevel.Debug
                );
                UpdateEncryptorRatchet(_session.ProtocolVersion);
                return;
            }

            if (commit.IsFailed)
            {
                _ = _logger.WriteLog(
                    $"Commit result failed, transaction id: {transitionId}, getting new key package...", LogLevel.Debug
                );

                SendMLSInvalidCommitWelcomeAsync(transitionId);
                HandleDaveProtocolInit(_session.ProtocolVersion);
            }
            else
            {
                _ = _logger.WriteLog(
                    $"Commit result succeeded, preparing protocol transition for id {transitionId}...", LogLevel.Debug
                );
                PrepareProtocolTransition(transitionId, _session.ProtocolVersion);
            }
        }

        public void PrepareProtocolTransition(ushort transitionId, ushort protocolVersion)
        {
            _ = _logger.WriteLog(
                $"Preparing to transition to protocol version {protocolVersion} (transition #{transitionId})",
                LogLevel.Debug
            );

            foreach ((ulong id, DaveDecryptor? decryptor) in _decryptors)
            {
                if (id == SelfUserId)
                {
                    continue;
                }

                decryptor.PrepareTransition(_session, id, protocolVersion);
            }

            UpdateEncryptorRatchet(protocolVersion);

            if (transitionId is DaveProtocol.InitTransitionId)
            {
                DaveReady?.Invoke(this, EventArgs.Empty);
                return;
            }

            _preparedTransitions[transitionId] = protocolVersion;
            SendDaveProtocolReadyForTransitionAsync(transitionId);
        }

        public void HandleDaveProtocolInit(ushort protocolVersion)
        {
            _ = _logger.WriteLog($"Init dave protocol session, version {protocolVersion}", LogLevel.Debug);

            if (protocolVersion > DaveProtocol.DisabledProtocolVersion)
            {
                HandlePrepareEpoch(DaveProtocol.MLSNewGroupExpectedEpoch, protocolVersion);
            }
            else
            {
                PrepareProtocolTransition(DaveProtocol.InitTransitionId, protocolVersion);
                ExecuteProtocolTransition(DaveProtocol.InitTransitionId);
            }
        }

        public void HandlePrepareEpoch(ulong epoch, ushort protocolVersion)
        {
            if (epoch is not DaveProtocol.MLSNewGroupExpectedEpoch)
            {
                return;
            }

            _ = _logger.WriteLog($"Initializing dave session: epoch {epoch}, protocol version {protocolVersion}");

            _session.Initialize(
                protocolVersion,
                channelId,
                SelfUserId
            );

            byte[] keyPackage = _session.GetMarshalledKeyPackage();
            SendMLSKeyPackageAsync(keyPackage);
        }

        public void ExecuteProtocolTransition(ushort transitionId)
        {
            if (!_preparedTransitions.TryRemove(transitionId, out ushort protocolVersion))
            {
                _ = _logger.WriteLog(
                    $"Unexpected transition id: {transitionId}", LogLevel.Warning
                );
                return;
            }

            _ = _logger.WriteLog(
                $"Executing transition to protocol version {protocolVersion} (transition #{transitionId})",
                LogLevel.Debug
            );
            DaveReady?.Invoke(this, EventArgs.Empty);

            if (protocolVersion is DaveProtocol.DisabledProtocolVersion)
            {
                _session.Reset();
                Encryptor.IsInPassthroughMode = true;
            }
        }

        private bool SendMLSCommitWelcomeAsync(ReadOnlyMemory<byte> welcomeMessage)
        {
            return _client.SendVoiceBinary(
                VoiceOpCode.DAVE_MLS_Commit_Welcome,
                welcomeMessage.ToArray(), CancellationToken.None
            );
        }

        private bool SendMLSInvalidCommitWelcomeAsync(ushort transitionId)
        {
            return _client.SendVoicePacket(
                new VoicePacketD<DaveMLSTransitionParams>
                {
                    op = VoiceOpCode.DAVE_MLS_Invalid_Commit_Welcome,
                    d = new DaveMLSTransitionParams { TransitionId = transitionId }
                },
                CancellationToken.None
            );
        }

        private bool SendMLSKeyPackageAsync(ReadOnlyMemory<byte> mlsKeyPackage)
        {
            return _client.SendVoiceBinary(
                VoiceOpCode.DAVE_MLS_Key_Package,
                mlsKeyPackage.ToArray(), CancellationToken.None
            );
        }

        private bool SendDaveProtocolReadyForTransitionAsync(ushort transitionId)
        {
            return _client.SendVoicePacket(
                new VoicePacketD<DaveMLSTransitionParams>
                {
                    op = VoiceOpCode.DAVE_Transition_Ready,
                    d = new DaveMLSTransitionParams { TransitionId = transitionId }
                },
                CancellationToken.None
            );
        }

        private void UpdateEncryptorRatchet(ushort protocolVersion)
        {
            DaveKeyRatchet? ratchet = _session.GetKeyRatchet(SelfUserId);

            bool isDisabled = protocolVersion is DaveProtocol.DisabledProtocolVersion || ratchet is null;

            Encryptor.IsInPassthroughMode = isDisabled;

            if (!isDisabled)
            {
                Encryptor.Ratchet = ratchet;
            }
        }
    }
}