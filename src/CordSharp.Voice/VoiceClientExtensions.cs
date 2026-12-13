using System;
using System.Net.WebSockets;
using CordSharp.Voice.Audio;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.Voice
{
    public static class VoiceClientExtensions
    {
        /// <summary>
        ///     Joins a voice channel with a new <see cref="VoiceClient" /> (see <see cref="DiscordClient.JoinVoice" />).
        ///     It replaces the guild's previous voice client.
        /// </summary>
        /// <param name="empty">The stream from <see cref="VoiceClient.SendVoice" /> ended on its own</param>
        /// <param name="playerDc">The voice connection closed</param>
        /// <param name="playerVoiceReady">The connection can send audio</param>
        /// <param name="forceRejoin">Ignore the cached voice session and ask Discord for a fresh one by leaving and rejoining.</param>
        /// <param name="receiveAudio">
        ///     Join undeafened and raise <see cref="VoiceClient.AudioReceived" /> for incoming audio. Off by default:
        ///     the bot joins self-deafened.
        /// </param>
        /// <param name="mixer">A mixer to keep across reconnects, null for a new one</param>
        public static VoiceClient CreateVoice(this DiscordClient client, Channel channel, EventHandler<EventArgs> empty,
            EventHandler<WebSocketCloseStatus> playerDc, EventHandler<EventArgs> playerVoiceReady,
            bool forceRejoin = false, bool receiveAudio = false, AudioMixer? mixer = null)
        {
            VoiceClient voiceClient = new VoiceNative(client, client.Logger) { ReceiveAudio = receiveAudio };
            if (mixer != null)
            {
                voiceClient.Mixer = mixer;
            }

            voiceClient.SetCallback(empty, playerDc, playerVoiceReady);
            client.JoinVoice(channel, voiceClient, !receiveAudio, forceRejoin);
            return voiceClient;
        }
    }
}
