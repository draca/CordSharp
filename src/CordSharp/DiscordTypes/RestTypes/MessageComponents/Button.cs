namespace CordSharp.DiscordTypes.RestTypes
{
    public class Button : MessageComponent
    {
        public bool? disabled;
        public Emoji? emoji;
        public string? label;
        public int style;
        public string? url;

        public Button(string custom_id, int style, string? label = null, Emoji? emoji = null, bool? disabled = null,
            string? url = null) : base(custom_id, ComponentTypes.Button)
        {
            this.style = style;
            this.label = label;
            this.emoji = emoji;
            this.disabled = disabled;
            this.url = url;
        }
    }
}