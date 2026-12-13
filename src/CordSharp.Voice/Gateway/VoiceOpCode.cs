namespace CordSharp.Voice.Gateway
{
    public enum VoiceOpCode
    {
        Identify = 0,
        Select_Protocol,
        Ready,
        Heartbeat,
        Session_Description,
        Speaking,
        Heartbeat_ACK,
        Resume,
        Hello,
        Resumed,
        Clients_Connect = 11,
        Video = 12,
        Client_Disconnect = 13,
        Media_Sink_Wants = 15,
        Session_Update,
        Client_flags = 18,
        Speed_Test = 19,
        Client_Platform = 20,
        DAVE_Prepare_Transition = 21,
        DAVE_Execute_Transition,
        DAVE_Transition_Ready,
        DAVE_Prepare_Epoch,
        DAVE_MLS_External_Sender,
        DAVE_MLS_Key_Package,
        DAVE_MLS_Proposals,
        DAVE_MLS_Commit_Welcome,
        DAVE_MLS_Announce_Commit_Transition,
        DAVE_MLS_Welcome,
        DAVE_MLS_Invalid_Commit_Welcome
    }
}