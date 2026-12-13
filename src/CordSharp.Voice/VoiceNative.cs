using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using CordSharp.Voice.Audio;
using CordSharp.Voice.Dave;
using CordSharp.DiscordTypes;
using CordSharp.Voice.Rtp;
using CordSharp.DiscordTypes.Gateway;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Voice.Gateway;
using CordSharp.Voice.LibSodium;
using CordSharp.Voice.Opus;
using CordSharp.Logging;

namespace CordSharp.Voice
{
    internal class VoiceNative : VoiceClient
    {
        // Consecutive frames that may fail to encrypt (DAVE key changes) before the connection is considered broken
        private const int MaxConsecutiveEncryptFailures = 250;

        private static readonly ArrayPool<byte> BufferPool = ArrayPool<byte>.Shared;

        // Silence frames sent when audio stops, so the receivers' decoders don't interpolate (Discord's docs ask for 5)
        private const int TrailingSilenceFrames = 5;

        // Tracks that are playing but buffering keep the speaking state for this many silent frames before it drops
        private const int MaxSilentFramesWhileSpeaking = 25; // 500 ms

        // Falling behind by up to this much is caught up by sending the overdue frames back to back. Only beyond it
        // is the frame clock reset (the old code reset on any lateness, so every stall slowed the song down for good).
        private static readonly TimeSpan MaxCatchUp = TimeSpan.FromMilliseconds(200);

        // Frames sent later than this count as late in the timing stats
        private static readonly TimeSpan LateFrameThreshold = TimeSpan.FromMilliseconds(5);
        private static readonly TimeSpan TimingStatsInterval = TimeSpan.FromSeconds(10);

        private readonly object StartLock = new();
        private readonly object disconnectLock = new();
        private readonly DiscordClient discordGateway;

        // Recording hooks for CordSharp.LiveTests (test vectors), for every voice connection. Null in normal use.

        /// <summary>Every voice websocket message (JSON or binary DAVE opcode), by guild id</summary>
        internal static Action<ulong, byte[]> RawVoiceObserver;

        /// <summary>Every received voice UDP packet before decryption, by guild id</summary>
        internal static Action<ulong, byte[]> RawVoiceUdpObserver;
        private readonly IDiscordLogger logger;

        private readonly Dictionary<VoiceOpCode, Action<VoicePacket>> voiceOpHandlers = new();

        // Who sends on which ssrc, learned from Speaking (op 5). Needed to pick the user's DAVE decryptor.
        private readonly ConcurrentDictionary<uint, ulong> ssrcUsers = new();

        private readonly object legacyTrackLock = new();
        private StreamTrack legacyTrack; // the stream from SendVoice
        private uint OctetSent;
        private int ___sequence;
        private long ___timestamp;
        private AudioFormat audioFormat;
        private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
        private CancellationTokenSource ctControl = new();
        private CancellationTokenSource ctEncode = new();
        private CancellationTokenSource ctHeartBeat = new();
        private CancellationTokenSource ctSendLoop;

        private CancellationTokenSource ctWS = new();

        private Channel currentChannel;
        private DaveSessionManager daveSessionManager;

        /// <summary>True once DAVE end-to-end encryption is negotiated (protocol version above 0)</summary>
        internal bool DaveActive => daveSessionManager is { IsDisabled: false };

        /// <summary>DAVE is on but has no group yet (alone in the call), so frames go out unencrypted by DAVE</summary>
        internal bool DavePassthrough => daveSessionManager?.Encryptor.IsInPassthroughMode ?? true;
        private string endpoint;
        private Thread heartBeatThread;
        private int heartbeat_interval = -1;
        private string ip = "";
        private DateTime lastHeartbeat;

        private Opus.Opus mainOpusEncoder;
        private EncryptionMode mode = EncryptionMode.aead_aes256_gcm_rtpsize;
        private string myip = "";
        private int myport;
        private int nonce;
        private uint packetsSent;
        private int port;
        private byte[] secret_key;
        private int? seq;
        private string session_id;
        private uint ssrc;

        private int t;
        private string token;
        private UdpClient udpClient;

        private DiscordGateway voiceGateway;

        private Uri voiceUri;

        public VoiceNative(DiscordClient discordGateway, IDiscordLogger logger)
        {
            this.discordGateway = discordGateway;
            this.logger = logger;

            QueueEmpty += Empty;
            PlayerDisconnect += PlayerDisconnectFunc;
            PlayerVoiceReady += PlayerVoiceReadyFunc;

            //json DAVE handlers
            voiceOpHandlers.Add(VoiceOpCode.DAVE_Prepare_Epoch, HandleDave);
            voiceOpHandlers.Add(VoiceOpCode.DAVE_Execute_Transition, HandleDave);
            voiceOpHandlers.Add(VoiceOpCode.DAVE_Prepare_Transition, HandleDave);

            //BINARY DAVE handlers
            voiceOpHandlers.Add(VoiceOpCode.DAVE_MLS_External_Sender, HandleDave);
            voiceOpHandlers.Add(VoiceOpCode.DAVE_MLS_Proposals, HandleDave);
            voiceOpHandlers.Add(VoiceOpCode.DAVE_MLS_Announce_Commit_Transition, HandleDave);
            voiceOpHandlers.Add(VoiceOpCode.DAVE_MLS_Welcome, HandleDave);

            //json handlers
            voiceOpHandlers.Add(VoiceOpCode.Client_Disconnect, ClientDisconnect);
            voiceOpHandlers.Add(VoiceOpCode.Clients_Connect, ClientsConnect);
            voiceOpHandlers.Add(VoiceOpCode.Hello, HandleHello);
            voiceOpHandlers.Add(VoiceOpCode.Ready, HandleReady);

            voiceOpHandlers.Add(VoiceOpCode.Heartbeat_ACK, HandleHeartBeatAck);
            voiceOpHandlers.Add(VoiceOpCode.Session_Description, HandleSessionDescription);
            voiceOpHandlers.Add(VoiceOpCode.Speaking, HandleVoiceSpeaking);
            voiceOpHandlers.Add(VoiceOpCode.Resumed, HandleResumed);
        }

        public StateMachine<VoiceStateE> state { get; private set; }

        private event EventHandler<EventArgs> QueueEmpty;

        private event EventHandler<WebSocketCloseStatus> PlayerDisconnect;

        private event EventHandler<EventArgs> PlayerVoiceReady;

        public override int? GetSequenceNumber()
        {
            return seq;
        }

        private void Init(ulong guild_id, ulong userId)
        {
            endpoint = "";
            ip = "";
            port = 0;
            mode = EncryptionMode.aead_aes256_gcm_rtpsize;
            secret_key = null;
            ssrc = 0;
            nonce = 0;
            myip = "";
            myport = 0;
            heartbeat_interval = -1;
            seq = null;

            ___sequence = 0;
            ___timestamp = 0;
            packetsSent = 0;
            OctetSent = 0;

            ctWS.Cancel();

            ctControl.Cancel();
            ctHeartBeat.Cancel();
            ctEncode.Cancel();

            ctWS = new CancellationTokenSource();
            ctControl = new CancellationTokenSource();
            ctHeartBeat = new CancellationTokenSource();
            ctEncode = new CancellationTokenSource();

            CloseUdp();
            voiceGateway = new DiscordGateway(this, logger, HandleGatewayDisconnect);

            if (daveSessionManager != null)
            {
                daveSessionManager.Dispose();
                daveSessionManager = null;
            }

            daveSessionManager = new DaveSessionManager(voiceGateway, userId, currentChannel.id, logger);
            daveSessionManager.RegisterDaveReadyHandler(HandleDaveReady);
            daveSessionManager.RegisterMLSFailureHandler(HandleMLSFailure);

            state = new StateMachine<VoiceStateE>(logger, $"Voice-{guild_id} ");
        }

        public AudioFormat GetAudioFormat()
        {
            return audioFormat;
        }

        private void Empty(object sender, EventArgs e)
        {
            _ = logger.WriteLog("Queue Empty", LogLevel.Debug);
        }

        private void PlayerDisconnectFunc(object sender, WebSocketCloseStatus e)
        {
            _ = logger.WriteLog("PlayerDisconnect", LogLevel.Debug);
        }

        private void PlayerVoiceReadyFunc(object sender, EventArgs e)
        {
            _ = logger.WriteLog("PlayerVoiceReady", LogLevel.Debug);
        }

        public override void Start(Channel channel, ulong userId)
        {
            if (state != null && state.state != VoiceStateE.IDLE)
            {
                return;
            }

            currentChannel = channel;

            const int sampleDuration = 20;
            const int sampleRate = 48000;

            audioFormat = new AudioFormat(sampleRate, 2, VoiceApplication.Music, channel.bitrate ?? 131072);
            mainOpusEncoder = new Opus.Opus(audioFormat);

            Init(channel.guild_id, userId);

            state.SetState(VoiceStateE.CONNECTING);
            StartSendLoop();
        }

        public override void Stop()
        {
            // Go IDLE first so the teardown below (aborted receive, closed socket) is not reported as a disconnect
            lock (disconnectLock)
            {
                state?.SetState(VoiceStateE.IDLE);
            }

            session_id = "";
            token = "";
            endpoint = "";

            ___sequence = 0;
            ___timestamp = 0;
            packetsSent = 0;
            OctetSent = 0;

            ctControl?.Cancel();
            ctHeartBeat?.Cancel();
            ctSendLoop?.Cancel();

            try
            {
                voiceGateway?.Disconnect(ctWS.Token);
            }
            catch (Exception e)
            {
                _ = logger.WriteLog($"Voice gateway disconnect failed: {e.Message}", LogLevel.Debug);
            }

            CloseUdp();

            daveSessionManager?.Dispose();
            daveSessionManager = null;
        }

        private void CloseUdp()
        {
            UdpClient old = udpClient;
            udpClient = null;
            try
            {
                old?.Dispose();
            }
            catch
            {
            }
        }

        /// <summary>
        ///     Raises a player event on the thread pool. Exceptions are logged instead of disappearing with the task.
        /// </summary>
        private void RaiseSafe(string name, Action action)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    _ = logger.WriteLog($"{name} handler failed: {e}", LogLevel.Error);
                }
            });
        }

        /// <summary>
        ///     Reads the UDP socket until it is closed or replaced: decrypts each RTP packet (transport, then the
        ///     sender's DAVE layer), optionally decodes it and raises AudioReceived.
        /// </summary>
        private void VoiceRecieveThreadFunc(object istate)
        {
            UdpClient udp = (UdpClient)istate;
            Dictionary<uint, OpusDecoder> decoders = new();
            byte[] pcmBuffer = new byte[23040]; // 120 ms of 48 kHz stereo 16-bit, the largest Opus frame

            _ = logger.WriteLog("Voice receive started", LogLevel.Debug);
            try
            {
                while (ReferenceEquals(udp, udpClient))
                {
                    IPEndPoint remoteEndPoint = null;
                    byte[] packet;
                    try
                    {
                        packet = udp.Receive(ref remoteEndPoint);
                    }
                    catch (Exception e) when (e is SocketException || e is ObjectDisposedException)
                    {
                        break;
                    }

                    try
                    {
                        HandleReceivedPacket(packet, decoders, pcmBuffer);
                    }
                    catch (Exception e)
                    {
                        _ = logger.WriteLog($"Voice receive failed for a packet: {e.Message}", LogLevel.DebugSpam);
                    }
                }
            }
            finally
            {
                foreach (OpusDecoder decoder in decoders.Values)
                {
                    mainOpusEncoder?.DestroyDecoder(decoder);
                }

                _ = logger.WriteLog("Voice receive stopped", LogLevel.Debug);
            }
        }

        private void HandleReceivedPacket(byte[] packet, Dictionary<uint, OpusDecoder> decoders, byte[] pcmBuffer)
        {
            RawVoiceUdpObserver?.Invoke(currentChannel?.guild_id ?? 0, packet);
            if (!HasAudioReceivers || RtpReceive.IsRtcp(packet) ||
                !RtpReceive.TryDecrypt(packet, secret_key, mode, out RtpHeader header, out byte[] frame))
            {
                return;
            }

            ssrcUsers.TryGetValue(header.Ssrc, out ulong userId);

            DaveSessionManager dave = daveSessionManager;
            if (dave != null && userId != 0 && !dave.IsDisabled &&
                dave.TryGetDecryptor(userId, out DaveDecryptor decryptor))
            {
                if (decryptor.Decrypt(frame, MediaType.Audio, out IMemoryOwner<byte> plain, out int size) !=
                    DecryptorResultCode.Success)
                {
                    plain.Dispose();
                    return;
                }

                frame = plain.Memory[..size].ToArray();
                plain.Dispose();
            }
            else if (dave != null && !dave.IsDisabled)
            {
                // DAVE is on but the sender (or their decryptor) is unknown, the frame can't be decrypted yet
                return;
            }

            byte[] pcm = null;
            if (DecodeReceivedAudio && mainOpusEncoder != null && frame.Length > 0)
            {
                if (!decoders.TryGetValue(header.Ssrc, out OpusDecoder decoder))
                {
                    decoder = mainOpusEncoder.CreateDecoder();
                    decoders[header.Ssrc] = decoder;
                }

                Span<byte> target = pcmBuffer;
                mainOpusEncoder.Decode(decoder, frame, ref target, false, out _);
                pcm = target.ToArray();
            }

            OnAudioReceived(new VoiceReceivedEventArgs
            {
                UserId = userId,
                Ssrc = header.Ssrc,
                Sequence = header.Sequence,
                Timestamp = header.Timestamp,
                Opus = frame,
                Pcm = pcm
            });
        }

        private void SendSpeaking(int speaking = 1)
        {
            _ = logger.WriteLog("Voice SendSpeaking  ", LogLevel.Debug);
            VoicePacketD<VoiceSpeaking> packet = new();

            packet.op = VoiceOpCode.Speaking;

            packet.d = new VoiceSpeaking(speaking, 0, ssrc, discordGateway.CurrentUser.id);
            voiceGateway.SendVoicePacket(packet, ctWS.Token);
        }

        private void SendHeartbeat()
        {
            _ = logger.WriteLog("Voice SendHeartbeat  ", LogLevel.DebugSpam);
            lastHeartbeat = DateTime.UtcNow;
            t = new Random().Next();
            VoicePacketD<VoiceHeartbeat> packet = new();

            packet.op = VoiceOpCode.Heartbeat;

            packet.d = new VoiceHeartbeat(t, seq);
            voiceGateway.SendVoicePacket(packet, ctWS.Token);
        }

        private void StartHeartBeat()
        {
            ctHeartBeat?.Cancel();
            ctHeartBeat = new CancellationTokenSource();
            CancellationToken heartBeatToken = ctHeartBeat.Token;
            heartBeatThread = new Thread(() => HeartBeatThread(heartBeatToken));
            heartBeatThread.IsBackground = true;
            heartBeatThread.Start();
        }

        private void HandleHeartBeatAck(VoicePacket packet)
        {
            VoicePacketD<HeartbeatAck> ackpacket = packet.GetAs<HeartbeatAck>();

            if (ackpacket != null && ackpacket.d.t == t)
            {
                _ = logger.WriteLog("Voice Valid ack  ", LogLevel.DebugSpam);
            }
        }

        private void HandleSessionDescription(VoicePacket packet)
        {
            VoicePacketD<VoiceSessionDescription> sessionPacket = packet.GetAs<VoiceSessionDescription>();

            if (sessionPacket == null || sessionPacket.d == null)
            {
                _ = logger.WriteLog("SessionDescription failed", LogLevel.Warning);
                return;
            }

            EncryptionMode discordMode = Enum.Parse<EncryptionMode>(sessionPacket.d!.mode);

            if (mode != discordMode)
            {
                _ = logger.WriteLog($"discord mode {discordMode} selected mode {mode}", LogLevel.Error);
            }

            secret_key = sessionPacket.d.secret_key;
            ___sequence = 0;
            ___timestamp = 0;
            ;

            if (sessionPacket.d.dave_protocol_version == 0 || daveSessionManager.Encryptor.ProtocolVersion == 1)
            {
                state.SetState(VoiceStateE.CONNECTED_VOICE_READY);
                RaiseSafe("PlayerVoiceReady", () => PlayerVoiceReady?.Invoke(this, new EventArgs()));
            }
            else
            {
                state.SetState(VoiceStateE.PENDING_DAVE);
                daveSessionManager.HandleDaveProtocolInit(sessionPacket.d.dave_protocol_version);
                daveSessionManager.GetOrCreateDecryptor(discordGateway.CurrentUser.id);
            }
        }

        private void HandleDaveReady(object sender, EventArgs e)
        {
            state.SetState(VoiceStateE.CONNECTED_VOICE_READY);
            RaiseSafe("PlayerVoiceReady", () => PlayerVoiceReady?.Invoke(this, new EventArgs()));
        }

        private void HandleMLSFailure(object sender, EventArgs e)
        {
            _ = logger.WriteLog("MLS Failure, disconnecting", LogLevel.Error);
            HandleDisconnect(this, WebSocketCloseStatus.InternalServerError);
        }

        private void SendIdentify()
        {
            _ = logger.WriteLog("Voice SendIdentify  ", LogLevel.Debug);
            VoicePacketD<VoiceIdentify> packet = new();
            packet.op = VoiceOpCode.Identify;

            VoiceIdentify id = new(currentChannel.guild_id.ToString(),
                discordGateway.CurrentUser.id.ToString(), session_id, token, currentChannel.id.ToString(), 1);

            packet.d = id;
            voiceGateway.SendVoicePacket(packet, ctWS.Token);
        }

        private void SendResume()
        {
            _ = logger.WriteLog("Voice SendResume  ", LogLevel.Debug);
            VoicePacketD<VoiceResume> packet = new();
            packet.op = VoiceOpCode.Resume;

            VoiceResume id = new(currentChannel.guild_id.ToString(), session_id, token, seq.Value,
                currentChannel.id.ToString());

            packet.d = id;
            voiceGateway.SendVoicePacket(packet, ctWS.Token);
        }

        private void HeartBeatThread(CancellationToken token)
        {
            _ = logger.WriteLog(" Voice HeartBeat Started");
            while (!token.IsCancellationRequested)
            {
                // This is a raw Thread: an unhandled exception here would take down the whole process
                try
                {
                    if (heartbeat_interval > 0)
                    {
                        TimeSpan timesinceHeartbeat = DateTime.UtcNow - lastHeartbeat;

                        int timeToNextHeartBeat = (int)(heartbeat_interval - timesinceHeartbeat.TotalMilliseconds);
                        if (timeToNextHeartBeat > 0 && token.WaitHandle.WaitOne(timeToNextHeartBeat))
                        {
                            break; // cancelled while waiting
                        }

                        SendHeartbeat();
                    }
                    else if (token.WaitHandle.WaitOne(100))
                    {
                        break; // no interval yet, don't spin
                    }

                    UdpClient udp = udpClient;
                    if (state.state == VoiceStateE.CONNECTED_VOICE_READY && udp != null)
                    {
                        _ = logger.WriteLog("Sending UDP keep Alive", LogLevel.DebugSpam);
                        udp.Send(new KeepAlive(ssrc).ToBinary());
                    }
                }
                catch (Exception e)
                {
                    if (token.IsCancellationRequested)
                    {
                        break;
                    }

                    _ = logger.WriteLog($"Voice heartbeat failed: {e.Message}", LogLevel.Warning);
                    token.WaitHandle.WaitOne(1000);
                }
            }
        }

        private bool Connect(bool resume)
        {
            try
            {
                voiceUri = new Uri($"wss://{endpoint}?v={DiscordConstants.VoiceApiVersion}&encoding=json");

                // Bounded so an unreachable voice server can't block the caller (the main gateway thread, while
                // holding StartLock) for long. A healthy handshake takes well under a second.
                using CancellationTokenSource connectTimeout =
                    CancellationTokenSource.CreateLinkedTokenSource(ctWS.Token);
                connectTimeout.CancelAfter(ConnectTimeout);
                voiceGateway.Connect(voiceUri, connectTimeout.Token);
            }
            catch (Exception ex)
            {
                _ = logger.WriteLog($"Voice connect to {endpoint} failed: {ex}", LogLevel.Error);
                return false;
            }

            if (voiceGateway.GetState() != WebSocketState.Open)
            {
                _ = logger.WriteLog($"Voice websocket not open after connect: {voiceGateway.GetState()}",
                    LogLevel.Error);
                return false;
            }

            state.SetState(VoiceStateE.CONNECTED);
            if (resume)
            {
                SendResume();
            }
            else
            {
                SendIdentify();
            }

            return true;
        }

        private void HandleHello(VoicePacket packet)
        {
            VoicePacketD<VoiceHello> hellopacket = packet.GetAs<VoiceHello>();

            if (hellopacket == null || hellopacket.d == null)
            {
                _ = logger.WriteLog("Set Heartbeat failed", LogLevel.Warning);
            }
            else
            {
                heartbeat_interval = (int)hellopacket.d.heartbeat_interval;
                _ = logger.WriteLog($"Voice Hello v = {hellopacket.d.v} ", LogLevel.Debug);
            }
        }

        private void SendSelectProtocol()
        {
            _ = logger.WriteLog("Voice SendSelectProtocol  ", LogLevel.Debug);
            VoicePacketD<SelectProtocol> packet = new();
            packet.op = VoiceOpCode.Select_Protocol;

            if (Sodium_aead_aes256gcm.IsAeadAes256GcmCompatible())
            {
                mode = EncryptionMode.aead_aes256_gcm_rtpsize;
            }
            else
            {
                mode = EncryptionMode.aead_xchacha20_poly1305_rtpsize;
            }

            _ = logger.WriteLog($"Selected encryption {mode.ToString()} for {ip}:{port}");
            SelectProtocol selectProtocol = new("udp", new ProtocolData(myip, myport, mode.ToString()));

            packet.d = selectProtocol;
            voiceGateway.SendVoicePacket(packet, ctWS.Token);
        }

        private void UdpCallback(IAsyncResult ar)
        {
            // Runs on the thread pool: an exception escaping here (e.g. the socket was replaced) kills the process
            try
            {
                UdpCallbackAux(ar);
            }
            catch (Exception e)
            {
                _ = logger.WriteLog($"Voice IP discovery failed: {e.Message}", LogLevel.Warning);
            }
        }

        private void UdpCallbackAux(IAsyncResult ar)
        {
            UdpClient udpClient = ((UdpState)ar.AsyncState).client;
            UdpState udpState = new(udpClient, (IPEndPoint)udpClient.Client.RemoteEndPoint);

            IPEndPoint local = (IPEndPoint)udpClient.Client.LocalEndPoint;

            byte[] receiveBytes = udpClient.EndReceive(ar, ref udpState.endpoint);
            IpDiscovery DiscovPacket = new(receiveBytes);

            _ = logger.WriteLog(
                $"UdpCallback myip {DiscovPacket.adress}:{DiscovPacket.port} local = {local.Address}:{local.Port}",
                LogLevel.Debug);

            myip = DiscovPacket.adress;
            myport = DiscovPacket.port;

            SendSelectProtocol();

            // Always read the socket: whether audio arrives is decided by the voice state (self_deaf), which can
            // change while connected (see ReceiveAudio)
            new Thread(VoiceRecieveThreadFunc) { IsBackground = true, Name = "Discord voice receive" }
                .Start(udpClient);
        }

        private void HandleDiscovery()
        {
            CloseUdp();
            udpClient = new UdpClient(ip, port);

            UdpState udpState = new(udpClient, (IPEndPoint)udpClient.Client.RemoteEndPoint);

            IpDiscovery DiscovPacket = new(1, ssrc, "", 0);
            byte[] packet = DiscovPacket.ToBinary();

            udpClient.Send(packet, packet.Length);

            udpClient.BeginReceive(UdpCallback, udpState);
        }

        private void HandleReady(VoicePacket data)
        {
            VoicePacketD<VoiceReady> readypacket = data.GetAs<VoiceReady>();

            if (readypacket == null || readypacket.d == null)
            {
                return;
            }

            _ = logger.WriteLog($"Received Voice Ready ip = {readypacket.d.ip}:{readypacket.d.port} ", LogLevel.Debug);
            uint oldssrc = ssrc;
            ip = readypacket.d.ip;
            port = readypacket.d.port;
            ssrc = readypacket.d.ssrc;

            if (daveSessionManager != null)
            {
                daveSessionManager.AssignSsrc(readypacket.d.ssrc);
            }

            if (oldssrc != ssrc)
            {
                packetsSent = 0;
                OctetSent = 0;
            }

            HandleDiscovery();
            StartHeartBeat();
        }

        private void HandleResumed(VoicePacket packet)
        {
            _ = logger.WriteLog($"Received Voice {packet.op} ip = {ip}:{port} ", LogLevel.Debug);
            HandleDiscovery();
        }

        private VoicePacket DecodePacket(byte[] ev)
        {
            VoicePacket packet = null;
            try
            {
                packet = VoicePacket.Decode(ev);
                if (packet != null && packet.seq.HasValue)
                {
                    _ = logger.WriteLog($"op {packet.op.ToString()} seq = {packet.seq}", LogLevel.Debug);
                    seq = packet.seq;
                }
            }
            catch (Exception e)
            {
                _ = logger.WriteLog($"Voice gateway message did not parse ({ev?.Length} bytes): {e.Message}",
                    LogLevel.Error);
            }

            return packet;
        }

        private void ControlThread(object istate)
        {
            CancellationToken ctToken = (CancellationToken)istate;

            _ = logger.WriteLog("Voice ControlThread started", LogLevel.Debug);

            while (!ctToken.IsCancellationRequested)
            {
                byte[] ev = voiceGateway.Receive(ctToken).GetAwaiter().GetResult();

                if (ev == null)
                {
                    if (ctToken.IsCancellationRequested)
                    {
                        break;
                    }

                    if (voiceGateway.GetState() != WebSocketState.Open)
                    {
                        // Socket is gone. Report it (no-op if Receive already did) and stop instead of spinning.
                        _ = logger.WriteLog("Voice websocket is no longer open, stopping ControlThread",
                            LogLevel.Debug);
                        ReportDisconnect(WebSocketCloseStatus.Empty);
                        break;
                    }

                    continue;
                }

                RawVoiceObserver?.Invoke(currentChannel?.guild_id ?? 0, ev);
                VoicePacket packet = DecodePacket(ev);

                if (packet == null)
                {
                    _ = logger.WriteLog($"Cannot decode packet {ev}", LogLevel.Debug);
                    continue;
                }

                bool success = voiceOpHandlers.TryGetValue(packet.op, out Action<VoicePacket> handler);
                if (success)
                {
                    try
                    {
                        handler(packet);
                    }
                    catch (Exception e)
                    {
                        // One bad packet must not kill the thread that reads the voice websocket
                        _ = logger.WriteLog($"Voice handler for {packet.op} failed: {e}", LogLevel.Error);
                    }
                }
                else
                {
                    _ = logger.WriteLog($"No handler for {packet.op}", LogLevel.Debug);
                }
            }

            _ = logger.WriteLog("Voice ControlThread stopped", LogLevel.Debug);
        }

        private void ClientDisconnect(VoicePacket packet)
        {
            VoicePacketD<VoiceClientDisconnect> voiceClientpacket = packet.GetAs<VoiceClientDisconnect>();
            daveSessionManager.RemoveUser(voiceClientpacket.d.user_id);
            foreach (KeyValuePair<uint, ulong> entry in ssrcUsers)
            {
                if (entry.Value == voiceClientpacket.d.user_id)
                {
                    ssrcUsers.TryRemove(entry.Key, out _);
                }
            }
        }

        private void ClientsConnect(VoicePacket packet)
        {
            VoicePacketD<VoiceClientConnects> voiceClientpacket = packet.GetAs<VoiceClientConnects>();
            daveSessionManager.GetOrCreateDecryptors(voiceClientpacket.d.user_ids);
        }

        private void HandleDave(VoicePacket packet)
        {
            if (packet.op == VoiceOpCode.DAVE_Prepare_Epoch)
            {
                _ = logger.WriteLog($"Received DAVE event {packet.op.ToString()})", LogLevel.Debug);
                VoicePacketD<DavePrepareEpoch> davePrepareEpoch = packet.GetAs<DavePrepareEpoch>();

                if (davePrepareEpoch.d.Epoch is not DaveProtocol.MLSNewGroupExpectedEpoch)
                {
                    return;
                }

                daveSessionManager.HandlePrepareEpoch(davePrepareEpoch.d.Epoch, davePrepareEpoch.d.ProtocolVersion);
            }
            else if (packet.op == VoiceOpCode.DAVE_Execute_Transition)
            {
                VoicePacketD<DaveMLSTransitionParams> transition = packet.GetAs<DaveMLSTransitionParams>();
                _ = logger.WriteLog(
                    $"Received DAVE event {packet.op.ToString()} TransitionId = {transition.d.TransitionId})",
                    LogLevel.Debug);
                daveSessionManager.ExecuteProtocolTransition(transition.d.TransitionId);
            }
            else if (packet.op == VoiceOpCode.DAVE_Prepare_Transition)
            {
                VoicePacketD<DavePrepareTransition> transition = packet.GetAs<DavePrepareTransition>();
                _ = logger.WriteLog(
                    $"Received DAVE event {packet.op.ToString()}  TransitionId = {transition.d.TransitionId})",
                    LogLevel.Debug);
                daveSessionManager.PrepareProtocolTransition(transition.d.TransitionId, transition.d.ProtocolVersion);
            }
            else
            {
                _ = logger.WriteLog($"Received DAVE event {packet.op.ToString()} with {packet.bytes.Length})",
                    LogLevel.Debug);
                daveSessionManager.OnBinaryMessage(packet);
            }
        }

        private void HandleVoiceSpeaking(VoicePacket packet)
        {
            VoicePacketD<VoiceSpeaking> speakingpacket = packet.GetAs<VoiceSpeaking>();

            if (speakingpacket == null || speakingpacket.d == null)
            {
                _ = logger.WriteLog("VoiceSpeaking failed", LogLevel.Warning);
                return;
            }

            _ = logger.WriteLog($"User {speakingpacket.d.UserId} is speaking", LogLevel.DebugSpam);

            if (speakingpacket.d.SSRC.HasValue && speakingpacket.d.UserId.HasValue)
            {
                ssrcUsers[speakingpacket.d.SSRC.Value] = speakingpacket.d.UserId.Value;
                VoiceSpeakingEventArgs args = new()
                {
                    UserId = speakingpacket.d.UserId.Value,
                    Ssrc = speakingpacket.d.SSRC.Value,
                    Speaking = speakingpacket.d.Speaking
                };
                RaiseSafe("UserSpeaking", () => OnUserSpeaking(args));
            }
        }

        public override void VoiceStateUpdate(VoiceState vstate)
        {
            lock (StartLock)
            {
                if (vstate.user_id != discordGateway.CurrentUser.id || vstate.guild_id != currentChannel.guild_id)
                {
                    return;
                }

                if (vstate.channel_id == null)
                {
                    // Bot was disconnected from voice (kicked, channel deleted, ...). Only matters once we have a session;
                    // the leave sent before a forced rejoin arrives while session_id is still empty.
                    _ = logger.WriteLog("VoiceStateUpdate: bot left voice", LogLevel.Debug);
                    if (!string.IsNullOrEmpty(session_id))
                    {
                        ReportDisconnect(WebSocketCloseStatus.EndpointUnavailable, true);
                    }

                    return;
                }

                bool sessionChanged = vstate.session_id != session_id;
                bool channelChanged = vstate.channel_id.Value != currentChannel.id;

                if (!sessionChanged && !channelChanged)
                {
                    // mute/deafen/etc. Nothing to do; reconnecting here used to tear down a working connection.
                    _ = logger.WriteLog("VoiceStateUpdate ignored (no session or channel change)", LogLevel.DebugSpam);
                    return;
                }

                _ = logger.WriteLog($"VoiceStateUpdate {vstate.session_id} channel {vstate.channel_id}",
                    LogLevel.Debug);
                session_id = vstate.session_id;

                if (channelChanged)
                {
                    Channel moved = discordGateway.GetCachedChannel(vstate.channel_id.Value);
                    if (moved != null)
                    {
                        moved.guild_id = currentChannel.guild_id;
                        currentChannel = moved;
                    }
                }

                RestartConnection();
            }
        }

        public override void VoiceServerUpdate(VoiceServerUpdate vstate)
        {
            lock (StartLock)
            {
                if (vstate.guild_id != currentChannel.guild_id)
                {
                    return;
                }

                // Discord sends endpoint = null while it allocates a voice server; wait for the next update
                if (string.IsNullOrEmpty(vstate.endpoint))
                {
                    _ = logger.WriteLog("VoiceServerUpdate without endpoint, waiting for the next one", LogLevel.Debug);
                    return;
                }

                if (vstate.endpoint == endpoint && vstate.token == token)
                {
                    return;
                }

                _ = logger.WriteLog($"VoiceServerUpdate {vstate.endpoint}", LogLevel.Debug);
                endpoint = vstate.endpoint;
                token = vstate.token;
                RestartConnection();
            }
        }

        /// <summary>
        ///     (Re)opens the voice websocket for the current session/server. Caller must hold StartLock.
        /// </summary>
        private void RestartConnection()
        {
            if (state.state == VoiceStateE.IDLE)
            {
                return; // stopped
            }

            ctControl.Cancel();
            ctControl = new CancellationTokenSource();
            ConnectAndStartControlThread(false, ctControl.Token);
        }

        private void ConnectAndStartControlThread(bool resume, CancellationToken cTtoken)
        {
            if (string.IsNullOrEmpty(endpoint) || string.IsNullOrEmpty(session_id) || string.IsNullOrEmpty(token))
            {
                return; // still waiting for the other half (state or server update)
            }

            if (Connect(resume))
            {
                new Thread(() => ControlThread(cTtoken)) { IsBackground = true, Name = "Discord voice control" }.Start();
            }
            else
            {
                ReportDisconnect(WebSocketCloseStatus.EndpointUnavailable, true);
            }
        }

        private void HandleGatewayDisconnect(object sender, WebSocketCloseStatus closeStatus)
        {
            if (!ReferenceEquals(sender, voiceGateway))
            {
                return; // a gateway from a previous Init
            }

            ReportDisconnect(closeStatus);
        }

        private void HandleDisconnect(object sender, WebSocketCloseStatus closeStatus)
        {
            ReportDisconnect(closeStatus);
        }

        /// <summary>
        ///     Tears down the connection and tells the player exactly once. Ignored after Stop() (IDLE) and when a
        ///     disconnect was already reported. While CONNECTING, gateway events are stale unless
        ///     <paramref name="duringConnect" />.
        /// </summary>
        private void ReportDisconnect(WebSocketCloseStatus closeStatus, bool duringConnect = false)
        {
            lock (disconnectLock)
            {
                if (state == null || state.state == VoiceStateE.IDLE || state.state == VoiceStateE.DISCONNECT)
                {
                    return;
                }

                if (state.state == VoiceStateE.CONNECTING && !duringConnect)
                {
                    return;
                }

                state.SetState(VoiceStateE.DISCONNECT);
            }

            try
            {
                voiceGateway.Disconnect(ctWS.Token);
            }
            catch
            {
            }

            ctControl.Cancel();
            ctHeartBeat.Cancel();

            WebSocketCloseStatus status = closeStatus;

            RaiseSafe("PlayerDisconnect", () => PlayerDisconnect?.Invoke(this, status));
            _ = logger.WriteLog($"Disconnect with code {status}");
        }

        private void StartSendLoop()
        {
            ctSendLoop?.Cancel();
            ctSendLoop = new CancellationTokenSource();
            CancellationToken token = ctSendLoop.Token;
            AudioMixer mixer = Mixer ??= new AudioMixer();
            // Highest priority: this thread is the 20 ms clock everyone hears
            new Thread(() => SendLoop(mixer, token))
            {
                IsBackground = true, Name = "Discord voice send", Priority = ThreadPriority.Highest
            }.Start();
        }

        /// <summary>
        ///     Runs for the life of the client. Pulls a frame from the mixer every 20 ms while it has something to play
        ///     and the connection is ready; otherwise it sleeps until a track is added (so a sound effect goes out on
        ///     the next tick) without sending anything. Not pulling while reconnecting keeps every track's position.
        /// </summary>
        private void SendLoop(AudioMixer mixer, CancellationToken token)
        {
            mixer.Attach(this);
            byte[] pcm = new byte[PcmFormat.FrameBytes];
            WaitHandle[] idleWait = [token.WaitHandle, mixer.WakeHandle];
            long frameDurationTicks = Math.Max(1,
                (long)Math.Round(audioFormat.TargetSampleDuration * (double)Stopwatch.Frequency / 1000));
            long nextFrameTimestamp = 0;
            bool speaking = false;
            int silentFrames = 0;
            int consecutiveEncryptFailures = 0;
            SendTimingStats timing = new();

            _ = logger.WriteLog("Voice send loop started", LogLevel.Debug);
            try
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        if (!SendLoopTick())
                        {
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        // A raw Thread: an escaping exception would take down the process. The loop lives as long
                        // as the client, so report the connection broken and keep going.
                        if (token.IsCancellationRequested)
                        {
                            break;
                        }

                        _ = logger.WriteLog($"Voice send failed: {ex}", LogLevel.Error);
                        speaking = false;
                        ReportDisconnect(WebSocketCloseStatus.InternalServerError, true);
                        token.WaitHandle.WaitOne(100);
                    }
                }
            }
            finally
            {
                mixer.Detach(this);
                _ = logger.WriteLog("Voice send loop stopped", LogLevel.Debug);
            }

            // One frame (or one wait); false when the loop was cancelled
            bool SendLoopTick()
            {
                if (state.state != VoiceStateE.CONNECTED_VOICE_READY)
                {
                    // Connecting, DAVE pending or reconnecting: nothing can go out, keep the tracks where they are
                    speaking = false;
                    token.WaitHandle.WaitOne(20);
                    return true;
                }

                MixResult mix = mixer.ReadFrame(pcm, this);
                if (mix == MixResult.Audio)
                {
                    silentFrames = 0;
                }
                else if (mix == MixResult.Idle || !speaking || ++silentFrames > MaxSilentFramesWhileSpeaking)
                {
                    if (speaking)
                    {
                        EndSpeaking(ref nextFrameTimestamp, frameDurationTicks, token);
                        speaking = false;
                        LogTimingStats(timing, true);
                    }

                    // Idle: wake on a new track. Buffering: poll, the track's data arrives without a wake.
                    WaitHandle.WaitAny(idleWait, mix == MixResult.Idle ? 100 : 5);
                    return true;
                }
                // else buffering for a moment: keep the clock and speaking state with a frame of silence

                if (!speaking)
                {
                    SendSpeaking();
                    speaking = true;
                    nextFrameTimestamp = Stopwatch.GetTimestamp();
                }

                SendResult result = SendVoiceFrame(pcm, ref nextFrameTimestamp, frameDurationTicks, token, true,
                    timing);
                LogTimingStats(timing);

                switch (result)
                {
                    case SendResult.Cancelled:
                        return false;
                    case SendResult.EncryptFailed:
                        // A single failed encrypt (keys rotating while someone joins) just drops this frame
                        if (++consecutiveEncryptFailures >= MaxConsecutiveEncryptFailures)
                        {
                            _ = logger.WriteLog($"{consecutiveEncryptFailures} frames failed to encrypt, reconnecting",
                                LogLevel.Error);
                            consecutiveEncryptFailures = 0;
                            ReportDisconnect(WebSocketCloseStatus.InternalServerError, true);
                        }

                        return true;
                    case SendResult.SendFailed when state.state == VoiceStateE.CONNECTED_VOICE_READY:
                        // A real UDP failure on a connection that claims to be ready: turn it into a disconnect
                        consecutiveEncryptFailures = 0;
                        ReportDisconnect(WebSocketCloseStatus.InternalServerError, true);
                        return true;
                    default:
                        consecutiveEncryptFailures = 0;
                        return true;
                }
            }
        }

        /// <summary>Trailing silence frames, then speaking off</summary>
        private void EndSpeaking(ref long nextFrameTimestamp, long frameDurationTicks, CancellationToken token)
        {
            byte[] silence = mainOpusEncoder.GetSilentFrame();
            for (int i = 0; i < TrailingSilenceFrames && state.state == VoiceStateE.CONNECTED_VOICE_READY; i++)
            {
                if (SendVoiceFrame(silence, ref nextFrameTimestamp, frameDurationTicks, token, false) ==
                    SendResult.Cancelled)
                {
                    return;
                }
            }

            try
            {
                SendSpeaking(0);
            }
            catch (Exception e)
            {
                _ = logger.WriteLog($"Speaking off failed: {e.Message}", LogLevel.Debug);
            }
        }

        private void LogTimingStats(SendTimingStats timing, bool final = false)
        {
            string summary = timing.TakeSummary(TimingStatsInterval, final);
            if (summary != null)
            {
                _ = logger.WriteLog(summary, LogLevel.Debug);
            }
        }

        /// <summary>
        ///     Send-loop timing, logged as a periodic Debug summary only when something went wrong in the interval.
        /// </summary>
        private sealed class SendTimingStats
        {
            private static readonly long LateTicks =
                (long)(LateFrameThreshold.TotalSeconds * Stopwatch.Frequency);

            private long intervalStart = Stopwatch.GetTimestamp();
            private int frames;
            private int lateFrames;
            private long maxLateTicks;
            private int clockResets;
            private long maxResetTicks;

            // GC activity over the interval, to tell GC pauses apart from scheduling/decoder stalls
            private TimeSpan gcPauseStart = GC.GetTotalPauseDuration();
            private int gen0Start = GC.CollectionCount(0);
            private int gen1Start = GC.CollectionCount(1);
            private int gen2Start = GC.CollectionCount(2);

            public void RecordSend(long lateTicks)
            {
                frames++;
                if (lateTicks > LateTicks)
                {
                    lateFrames++;
                    maxLateTicks = Math.Max(maxLateTicks, lateTicks);
                }
            }

            public void RecordClockReset(long behindTicks)
            {
                clockResets++;
                maxResetTicks = Math.Max(maxResetTicks, behindTicks);
            }

            public string TakeSummary(TimeSpan interval, bool force)
            {
                long now = Stopwatch.GetTimestamp();
                if (!force && now - intervalStart < interval.TotalSeconds * Stopwatch.Frequency)
                {
                    return null;
                }

                string summary = null;
                if (lateFrames > 0 || clockResets > 0)
                {
                    summary =
                        $"Voice timing: {lateFrames}/{frames} frames late (max {Ms(maxLateTicks)}ms), " +
                        $"{clockResets} clock resets (max behind {Ms(maxResetTicks)}ms); " +
                        $"GC paused {(GC.GetTotalPauseDuration() - gcPauseStart).TotalMilliseconds:0.0}ms " +
                        $"(gen0 {GC.CollectionCount(0) - gen0Start}, gen1 {GC.CollectionCount(1) - gen1Start}, " +
                        $"gen2 {GC.CollectionCount(2) - gen2Start})";
                }

                intervalStart = now;
                gcPauseStart = GC.GetTotalPauseDuration();
                gen0Start = GC.CollectionCount(0);
                gen1Start = GC.CollectionCount(1);
                gen2Start = GC.CollectionCount(2);
                frames = lateFrames = clockResets = 0;
                maxLateTicks = maxResetTicks = 0;
                return summary;
            }

            private static string Ms(long ticks)
            {
                return (ticks * 1000.0 / Stopwatch.Frequency).ToString("0.0",
                    System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        private Span<byte> CreateDiscordPacket(byte[] buffer, out int rtpPacketLength, bool encode = true)
        {
            byte[] rentedArray = BufferPool.Rent(buffer.Length);
            Span<byte> opusAudio = rentedArray.AsSpan(0, buffer.Length);

            if (encode)
            {
                mainOpusEncoder.Encode(buffer, ref opusAudio);
            }
            else
            {
                opusAudio = buffer;
            }

            Span<byte> fullVoicePacket = null;

            EncryptorResultCode result = daveSessionManager.Encryptor.Encrypt(opusAudio.ToArray(), MediaType.Audio,
                ssrc,
                out IMemoryOwner<byte>? encrypted, out int encryptedLength);

            BufferPool.Return(rentedArray);

            if (result is not EncryptorResultCode.Success)
            {
                _ = logger.WriteLog($"Failed to encrypt dave audio: {result}", LogLevel.Warning);
                encrypted.Dispose();
                rtpPacketLength = 0;
                return null;
            }

            RtpDataPacket voiceDataPacket = new((ushort)___sequence, (uint)___timestamp, ssrc,
                encrypted.Memory[..encryptedLength].ToArray());

            ___sequence = unchecked(___sequence + 1);
            OctetSent = unchecked((uint)voiceDataPacket.GetPayloadLength(mode) + OctetSent);
            packetsSent = unchecked(packetsSent + 1);

            // atomic, so a second sender on this connection can never reuse a transport nonce
            rtpPacketLength = voiceDataPacket.ToBinary(secret_key, Interlocked.Increment(ref nonce) - 1,
                out fullVoicePacket, mode);
            encrypted.Dispose();

            int increment = (int)Math.Floor(audioFormat.SampleRate / 1000.0 * audioFormat.TargetSampleDuration);
            ___timestamp = unchecked(___timestamp + increment);

            return fullVoicePacket;
        }

        private void SendControlPacket()
        {
            RtcpPacket rtcpPacket = new(2, RtcpType.SenderReport, ssrc, new List<RtcpReceiverReport>(),
                new RtcpSenderReport(RtcpSenderReport.ToNtpTime(DateTime.UtcNow), (uint)___timestamp,
                    packetsSent, OctetSent));

            _ = logger.WriteLog(
                $"Sender Report count {rtcpPacket.RtcpSenderReport!.PacketCount} bytes sent {rtcpPacket.RtcpSenderReport.OctetCount} RTP time {rtcpPacket.RtcpSenderReport.RtpTimeStamp}",
                LogLevel.DebugSpam);
            byte[] rtcpPacketBin = rtcpPacket.ToBinary();
            _ = udpClient?.SendAsync(rtcpPacketBin, rtcpPacketBin.Length);
        }

        private SendResult SendVoiceFrame(
            byte[] buffer,
            ref long nextFrameTimestamp,
            long frameDurationTicks,
            CancellationToken cancellationToken,
            bool encode = true,
            SendTimingStats timing = null)
        {
            if (!WaitUntil(nextFrameTimestamp, cancellationToken))
            {
                return SendResult.Cancelled;
            }

            timing?.RecordSend(Stopwatch.GetTimestamp() - nextFrameTimestamp);

            SendResult result = SendResult.Sent;
            int rtpPacketLength;
            Span<byte> packet = CreateDiscordPacket(buffer, out rtpPacketLength, encode);

            if (cancellationToken.IsCancellationRequested)
            {
                return SendResult.Cancelled;
            }

            if (packet.IsEmpty)
            {
                result = SendResult.EncryptFailed;
            }
            else
            {
                try
                {
                    UdpClient udp = udpClient ?? throw new InvalidOperationException("No UDP client");
                    // Synchronous send on the connected socket: no per-frame copy and no thread pool involvement
                    udp.Send(packet);

                    if (___sequence % (5000 / audioFormat.TargetSampleDuration) == 0)
                    {
                        SendControlPacket();
                    }
                }
                catch (Exception e)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return SendResult.Cancelled;
                    }

                    _ = logger.WriteLog($"Voice UDP send failed: {e.Message}", LogLevel.Warning);
                    result = SendResult.SendFailed;
                }
            }

            // Keep the frame clock running for dropped frames too, so timing stays correct.
            // When behind, the next frames go out immediately until the schedule is caught up; resetting the clock
            // on every late frame lost that time for good and made playback drift slower than real time.
            nextFrameTimestamp += frameDurationTicks;
            long behindTicks = Stopwatch.GetTimestamp() - nextFrameTimestamp;
            if (behindTicks > (long)(MaxCatchUp.TotalSeconds * Stopwatch.Frequency))
            {
                timing?.RecordClockReset(behindTicks);
                nextFrameTimestamp = Stopwatch.GetTimestamp();
            }

            if (!WaitUntil(nextFrameTimestamp, cancellationToken))
            {
                return SendResult.Cancelled;
            }

            return result;
        }

        private static bool WaitUntil(long targetTimestamp, CancellationToken cancellationToken)
        {
            long remainingTicks = targetTimestamp - Stopwatch.GetTimestamp();
            if (remainingTicks <= 0)
            {
                return !cancellationToken.IsCancellationRequested;
            }

            int delayMilliseconds =
                (int)(remainingTicks * 1000 / Stopwatch.Frequency) - 1;
            // A plain timed wait on this dedicated thread. Task.Delay completes through the thread pool, so a busy
            // pool (sync over async elsewhere, long downloads) woke the send loop late.
            if (delayMilliseconds > 0 && cancellationToken.WaitHandle.WaitOne(delayMilliseconds))
            {
                return false;
            }

            while (!cancellationToken.IsCancellationRequested &&
                   Stopwatch.GetTimestamp() < targetTimestamp)
            {
                Thread.SpinWait(1);
            }

            return !cancellationToken.IsCancellationRequested;
        }

        public override bool VoiceReady()
        {
            return state?.state == VoiceStateE.CONNECTED_VOICE_READY;
        }

        public override Channel GetCurrentChannel()
        {
            return currentChannel;
        }

        public override void StopSending()
        {
            StreamTrack track;
            lock (legacyTrackLock)
            {
                track = legacyTrack;
                legacyTrack = null;
            }

            track?.Stop();
        }

        public override bool IsSending()
        {
            lock (legacyTrackLock)
            {
                return legacyTrack is { IsFinished: false };
            }
        }

        public override void SendVoice(Stream instream)
        {
            StopSending();
            if (instream == null)
            {
                RaiseSafe("QueueEmpty", () => QueueEmpty?.Invoke(this, new EventArgs()));
                return;
            }

            StreamTrack track = new(instream);
            track.Ended += (_, e) =>
            {
                bool current;
                lock (legacyTrackLock)
                {
                    current = ReferenceEquals(legacyTrack, track);
                    if (current)
                    {
                        legacyTrack = null;
                    }
                }

                if (current && e.Reason == TrackEndReason.Finished)
                {
                    try
                    {
                        QueueEmpty?.Invoke(this, new EventArgs());
                    }
                    catch (Exception ex)
                    {
                        _ = logger.WriteLog($"End of stream handling failed: {ex}", LogLevel.Error);
                    }
                }
            };

            lock (legacyTrackLock)
            {
                legacyTrack = track;
            }

            Mixer.Add(track);
        }

        protected override void OnReceiveAudioChanged(bool receive)
        {
            Channel channel = currentChannel;
            if (channel == null || state == null || state.state == VoiceStateE.IDLE)
            {
                return; // not started: CreateVoice joins with the right deaf state
            }

            discordGateway.SendVoiceStateUpdate(new VoiceConnect(channel.guild_id, channel.id, false, !receive));
        }

        public override void SetCallback(EventHandler<EventArgs> empty, EventHandler<WebSocketCloseStatus> playerDc,
            EventHandler<EventArgs> playerVoiceReady)
        {
            PlayerDisconnect = playerDc;
            QueueEmpty = empty;
            PlayerVoiceReady = playerVoiceReady;
        }

        private enum SendResult
        {
            Sent,
            Cancelled,
            EncryptFailed,
            SendFailed
        }
    }
}