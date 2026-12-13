namespace CordSharp.DiscordTypes.Gateway
{
    public enum GatewayOpCode
    {
        Unknown = -1,
        Dispatch = 0,
        Heartbeat,
        Identify,
        Presence_Update,
        Voice_State_Update,
        Resume = 6,
        Reconnect,
        Request_Guild_Members,
        Invalid_Session,
        Hello,
        Heartbeat_ACK,
        Request_Soundboard_Sounds = 31
    }
}