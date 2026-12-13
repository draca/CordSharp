namespace CordSharp.DiscordTypes.RestTypes
{
    public class SelectDefaultValue
    {
        public ulong id;
        public string type;

        public SelectDefaultValue(ulong id, string type)
        {
            this.id = id;
            this.type = type;
        }
    }
}