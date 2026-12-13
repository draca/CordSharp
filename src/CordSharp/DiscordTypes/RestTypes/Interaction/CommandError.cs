namespace CordSharp.DiscordTypes.RestTypes
{
    /// <summary>Outcome a command handler records on an <see cref="Interaction" />.</summary>
    public enum CommandError
    {
        NoError,
        MissingParameter,
        NotFound,
        Forbidden,
        InvalidParameter,
        UnkownError
    }
}
