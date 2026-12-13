namespace CordSharp.DiscordTypes.RestTypes
{
    public class InteractionResponse
    {
        public InteractionCallbackData? data;
        public InteractionCallbackType type;

        public InteractionResponse(InteractionCallbackType type, InteractionCallbackData data)
        {
            this.type = type;
            this.data = data;
        }
    }
}