namespace CordSharp.DiscordTypes.RestTypes
{
    public enum ComponentTypes
    {
        ActionRow = 1,
        Button,
        StringSelect,
        TextInput,
        UserSelect,
        RoleSelect,
        MentionableSelect,
        ChannelSelect,

        // Components V2, need MessageFlags.IS_COMPONENTS_V2 on the message
        Section = 9,
        TextDisplay = 10,
        Thumbnail = 11,
        MediaGallery = 12,
        File = 13,
        Separator = 14,
        Container = 17,

        // Modals
        Label = 18,
        FileUpload = 19,
        RadioGroup = 21,
        CheckboxGroup = 22,
        Checkbox = 23
    }
}
