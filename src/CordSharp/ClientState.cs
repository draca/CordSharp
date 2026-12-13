namespace CordSharp
{
    public enum ClientState
    {
        Idle,
        Disconnected,
        Starting,
        Connecting,
        Hello,
        Identify,
        Resume,
        Ready
    }
}