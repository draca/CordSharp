using System;
using System.IO;
using System.Net.WebSockets;
using CordSharp.Voice.Audio;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.Voice
{
    /// <summary>A user started or stopped speaking in the voice channel</summary>
    public class VoiceSpeakingEventArgs : EventArgs
    {
        /// <summary>Speaking flags: 1 microphone, 2 soundshare, 4 priority. 0 stopped.</summary>
        public int Speaking { get; init; }

        public uint Ssrc { get; init; }
        public ulong UserId { get; init; }
    }

    /// <summary>One received audio frame (normally 20 ms)</summary>
    public class VoiceReceivedEventArgs : EventArgs
    {
        /// <summary>The Opus frame, already decrypted (transport and DAVE)</summary>
        public byte[] Opus { get; init; }

        /// <summary>16-bit little endian PCM, 48 kHz stereo. Null when VoiceClient.DecodeReceivedAudio is off.</summary>
        public byte[] Pcm { get; init; }

        public ushort Sequence { get; init; }
        public uint Ssrc { get; init; }
        public uint Timestamp { get; init; }

        /// <summary>0 until the user's speaking event mapped the ssrc to them</summary>
        public ulong UserId { get; init; }
    }

    public abstract class VoiceClient : IDiscordClient, IVoiceConnection
    {
        private volatile bool receiveAudio;

        /// <summary>
        ///     Receive audio from the channel: the bot is undeafened (Discord sends no audio to a deafened client) and
        ///     received frames are raised as <see cref="AudioReceived" />. Can be changed while connected, which only
        ///     updates the bot's voice state; the connection stays up.
        /// </summary>
        public bool ReceiveAudio
        {
            get => receiveAudio;
            set
            {
                if (receiveAudio == value)
                {
                    return;
                }

                receiveAudio = value;
                OnReceiveAudioChanged(value);
            }
        }

        /// <summary>
        ///     Everything sent to the channel is mixed from here. Set before Start to share one mixer across
        ///     reconnects: tracks then keep their position while the connection is rebuilt.
        /// </summary>
        public AudioMixer Mixer { get; set; } = new();

        /// <summary>Decode received audio to PCM as well as passing the Opus frame</summary>
        public bool DecodeReceivedAudio { get; set; } = true;

        public abstract int? GetSequenceNumber();
        public abstract void Start(Channel channel, ulong userId);
        public abstract void Stop();

        public abstract void VoiceStateUpdate(VoiceState vstate);

        public abstract void VoiceServerUpdate(VoiceServerUpdate vstate);

        /// <summary>
        ///     Plays a PCM stream as a track in <see cref="Mixer" />, replacing the stream from the previous call.
        ///     The "empty" callback runs when it ends on its own. Kept for simple single-stream use.
        /// </summary>
        public abstract void SendVoice(Stream stream);

        public abstract bool VoiceReady();

        public abstract void StopSending();

        public abstract Channel GetCurrentChannel();

        public abstract bool IsSending();

        public abstract void SetCallback(EventHandler<EventArgs> empty, EventHandler<WebSocketCloseStatus> playerDc,
            EventHandler<EventArgs> playerVoiceReady);

        /// <summary>Raised from the voice gateway thread when someone starts or stops speaking</summary>
        public event EventHandler<VoiceSpeakingEventArgs> UserSpeaking;

        /// <summary>Raised from the receive thread for every frame, only with <see cref="ReceiveAudio" /></summary>
        public event EventHandler<VoiceReceivedEventArgs> AudioReceived;

        protected void OnUserSpeaking(VoiceSpeakingEventArgs args)
        {
            UserSpeaking?.Invoke(this, args);
        }

        protected void OnAudioReceived(VoiceReceivedEventArgs args)
        {
            AudioReceived?.Invoke(this, args);
        }

        protected bool HasAudioReceivers => AudioReceived != null;

        protected virtual void OnReceiveAudioChanged(bool receive)
        {
        }
    }
}
