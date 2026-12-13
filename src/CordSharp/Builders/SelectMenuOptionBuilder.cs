using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.Builders
{
    public class SelectMenuOptionBuilder
    {
        private readonly string title;
        private readonly string value;

        public SelectMenuOptionBuilder(string title, string value)
        {
            this.title = title;
            this.value = value;
        }

        public SelectOption Build()
        {
            return new SelectOption(title, value);
        }
    }
}