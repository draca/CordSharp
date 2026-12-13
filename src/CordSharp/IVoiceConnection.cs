using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp
{
    /// <summary>
    ///     A voice connection the client keeps for one guild (CordSharp.Voice's <c>VoiceClient</c>). The client joins
    ///     the channel on the main gateway (op 4) and passes it the voice state and voice server it needs to connect;
    ///     see <see cref="DiscordClient.JoinVoice" />.
    /// </summary>
    public interface IVoiceConnection
    {
        /// <summary>Called by <see cref="DiscordClient.JoinVoice" /> before the client asks Discord to join</summary>
        void Start(Channel channel, ulong userId);

        /// <summary>Called when another connection replaces it, and from <see cref="DiscordClient.Stop" /></summary>
        void Stop();

        /// <summary>VOICE_STATE_UPDATE of the connection's guild, before the <see cref="ClientHandler" />s</summary>
        void VoiceStateUpdate(VoiceState state);

        /// <summary>VOICE_SERVER_UPDATE of the connection's guild</summary>
        void VoiceServerUpdate(VoiceServerUpdate server);
    }
}
