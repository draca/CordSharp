using CordSharp.DiscordTypes.RestTypes;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CordSharp.Tests.Types;

public class ModelTests
{
    [Fact]
    public void HighPermissionBitsDontWrapAround()
    {
        // The enum used to be an int, so 1 << 32 was 1 (CREATE_INSTANT_INVITE)
        Assert.Equal(1UL << 32, (ulong)Permissions.REQUEST_TO_SPEAK);
        Assert.Equal(1UL << 49, (ulong)Permissions.SEND_POLLS);
        Assert.Equal(1UL << 48, (ulong)Permissions.SET_VOICE_CHANNEL_STATUS);
        Assert.NotEqual(Permissions.CREATE_INSTANT_INVITE, Permissions.REQUEST_TO_SPEAK);
        Assert.True(PremissiondUtil.hasPremission((1UL << 40).ToString(), Permissions.MODERATE_MEMBERS));
    }

    [Fact]
    public void MessageFlagValuesMatchDiscord()
    {
        Assert.Equal(4096, (int)MessageFlags.SUPPRESS_NOTIFICATIONS);
        Assert.Equal(8192, (int)MessageFlags.IS_VOICE_MESSAGE);
        Assert.Equal(16384, (int)MessageFlags.HAS_SNAPSHOT);
        Assert.Equal(32768, (int)MessageFlags.IS_COMPONENTS_V2);
        Message message = new() { flags = (int)(MessageFlags.EPHEMERAL | MessageFlags.IS_COMPONENTS_V2) };
        Assert.True(message.HasFlag(MessageFlags.IS_COMPONENTS_V2));
        Assert.False(message.HasFlag(MessageFlags.LOADING));
    }

    private static (Guild Guild, GuildMember Member, Channel Channel) PermissionSetup()
    {
        const ulong guildId = 100;
        Guild guild = new(guildId, "g")
        {
            owner_id = 1,
            roles =
            [
                new Role("@everyone", guildId, permissions: ((ulong)(Permissions.VIEW_CHANNEL | Permissions.SEND_MESSAGES)).ToString()),
                new Role("mod", 200, permissions: ((ulong)Permissions.KICK_MEMBERS).ToString())
            ]
        };
        GuildMember member = new(guildId, new User(5, "u"), roles: [200]);
        Channel channel = new(300, ChannelType.GUILD_TEXT, guildId, "c", null) { permission_overwrites = [] };
        return (guild, member, channel);
    }

    [Fact]
    public void BasePermissionsCombineEveryoneAndRoles()
    {
        (Guild guild, GuildMember member, _) = PermissionSetup();

        Permissions permissions = guild.GetPermissions(member);

        Assert.Equal(Permissions.VIEW_CHANNEL | Permissions.SEND_MESSAGES | Permissions.KICK_MEMBERS, permissions);
    }

    [Fact]
    public void ChannelOverwritesApplyInOrder()
    {
        (Guild guild, GuildMember member, Channel channel) = PermissionSetup();
        channel.permission_overwrites =
        [
            // @everyone can't talk here, mods can, but this member is muted again
            new PermissionOverwrite(guild.id, OverwriteType.Role, Permissions.None, Permissions.SEND_MESSAGES),
            new PermissionOverwrite(200, OverwriteType.Role, Permissions.SEND_MESSAGES | Permissions.ATTACH_FILES,
                Permissions.None),
            new PermissionOverwrite(5, OverwriteType.Member, Permissions.None, Permissions.ATTACH_FILES)
        ];

        Permissions permissions = guild.GetPermissions(member, channel);

        Assert.True(permissions.HasFlag(Permissions.SEND_MESSAGES));
        Assert.False(permissions.HasFlag(Permissions.ATTACH_FILES));
        Assert.True(permissions.HasFlag(Permissions.VIEW_CHANNEL));
    }

    [Fact]
    public void OwnerAndAdminGetEverything()
    {
        (Guild guild, GuildMember member, Channel channel) = PermissionSetup();
        channel.permission_overwrites = [new PermissionOverwrite(5, OverwriteType.Member, Permissions.None, Permissions.All)];

        Assert.Equal(Permissions.All, guild.GetPermissions(new GuildMember(guild.id, new User(1, "owner")), channel));

        guild.roles[1].permissions = ((ulong)Permissions.ADMINISTRATOR).ToString();
        Assert.Equal(Permissions.All, guild.GetPermissions(member, channel));
    }

    [Fact]
    public void ChannelReadsTheNewFields()
    {
        Channel channel = JsonConvert.DeserializeObject<Channel>("""
            {"id":"1","type":11,"guild_id":"2","name":"t","parent_id":"3","owner_id":"4","topic":"x","nsfw":true,
             "rate_limit_per_user":5,"position":2,"last_message_id":"9",
             "permission_overwrites":[{"id":"7","type":1,"allow":"1024","deny":"0"}],
             "thread_metadata":{"archived":false,"auto_archive_duration":60,"locked":true},
             "available_tags":[{"id":"8","name":"bug","moderated":false}]}
            """)!;

        Assert.Equal(1UL, channel.id);
        Assert.Equal(2UL, channel.guild_id);
        Assert.Equal(3UL, channel.parent_id);
        Assert.Equal(4UL, channel.owner_id);
        Assert.Equal(9UL, channel.last_message_id);
        Assert.True(channel.IsThread());
        Assert.True(channel.thread_metadata.locked);
        Assert.Equal(OverwriteType.Member, channel.permission_overwrites[0].type);
        Assert.Equal(7UL, channel.permission_overwrites[0].id);
        Assert.Equal("bug", channel.available_tags[0].name);
    }

    [Fact]
    public void MessageReadsTheNewFields()
    {
        Message message = JsonConvert.DeserializeObject<Message>("""
            {"id":"1","channel_id":"2","guild_id":"3","type":19,"flags":4096,"pinned":true,"mention_everyone":false,
             "mentions":[{"id":"5","username":"a"}],"mention_roles":["6"],"webhook_id":"7",
             "edited_timestamp":"2026-01-01T00:00:00+00:00","nonce":"abc",
             "reactions":[{"count":2,"me":true,"emoji":{"id":null,"name":"👍"}}],
             "poll":{"question":{"text":"q"},"answers":[{"answer_id":1,"poll_media":{"text":"a"}}],
                     "expiry":"2026-01-02T00:00:00+00:00","allow_multiselect":false,"layout_type":1,
                     "results":{"is_finalized":false,"answer_counts":[{"id":1,"count":3,"me_voted":true}]}},
             "message_snapshots":[{"message":{"content":"forwarded"}}],
             "interaction_metadata":{"id":"8","type":2,"user":{"id":"9","username":"b"}}}
            """)!;

        Assert.Equal(3UL, message.guild_id);
        Assert.Equal(MessageType.REPLY, message.type);
        Assert.True(message.HasFlag(MessageFlags.SUPPRESS_NOTIFICATIONS));
        Assert.True(message.pinned);
        Assert.Equal(5UL, message.mentions[0].id);
        Assert.Equal(6UL, message.mention_roles[0]);
        Assert.Equal(7UL, message.webhook_id);
        Assert.Equal(2, message.reactions[0].count);
        Assert.Equal(3, message.poll.results.answer_counts[0].count);
        Assert.Equal("forwarded", message.message_snapshots[0].message.content);
        Assert.Equal(9UL, message.interaction_metadata.user.id);
    }

    [Fact]
    public void ComponentsV2RoundTrip()
    {
        List<MessageComponent> components =
        [
            new Container(
            [
                new TextDisplay("# Title"),
                new Section([new TextDisplay("text")], new Thumbnail(new UnfurledMediaItem("https://x/y.png"))),
                new Separator(true, SeparatorSpacing.Large),
                new MediaGallery([new MediaGalleryItem(new UnfurledMediaItem("attachment://a.png"))]),
                new ActionRow([new Button("b", 1, "Click")])
            ], 0xff0000)
        ];
        Message message = new(components: components) { flags = (int)MessageFlags.IS_COMPONENTS_V2 };

        string json = JsonConvert.SerializeObject(message);
        Message parsed = JsonConvert.DeserializeObject<Message>(json)!;

        Container container = Assert.IsType<Container>(Assert.Single(parsed.components!));
        Assert.Equal(0xff0000, container.accent_color);
        Assert.Equal("# Title", Assert.IsType<TextDisplay>(container.components[0]).content);
        Section section = Assert.IsType<Section>(container.components[1]);
        Assert.Equal("https://x/y.png", Assert.IsType<Thumbnail>(section.accessory).media.url);
        Assert.IsType<Separator>(container.components[2]);
        Assert.IsType<MediaGallery>(container.components[3]);
        Assert.IsType<Button>(Assert.IsType<ActionRow>(container.components[4]).components[0]);

        JObject raw = JObject.Parse(json);
        Assert.Equal(17, raw["components"]![0]!["type"]!.Value<int>());
        Assert.Equal(11, raw["components"]![0]!["components"]![1]!["accessory"]!["type"]!.Value<int>());
    }

    [Fact]
    public void ModalWithLabelsAndFileUploadFlattens()
    {
        InteractionData data = JsonConvert.DeserializeObject<InteractionData>("""
            {"custom_id":"m","components":[
              {"type":18,"component":{"type":4,"custom_id":"name","value":"Bob"}},
              {"type":18,"component":{"type":19,"custom_id":"files","values":["111"]}},
              {"type":1,"components":[{"type":4,"custom_id":"old","value":"x"}]}]}
            """)!;

        List<MessageComponent> flat = data.GetFlattenComponents();

        Assert.Equal(new[] { "name", "files", "old" }, flat.Select(c => c.custom_id));
        Assert.Equal("Bob", Assert.IsType<TextInput>(flat[0]).value);
        Assert.Equal("111", Assert.IsType<FileUpload>(flat[1]).values[0]);
    }

    [Fact]
    public void UnknownComponentsSurvive()
    {
        List<MessageComponent> parsed = JsonConvert.DeserializeObject<Message>(
            """{"components":[{"type":99,"custom_id":"z","shiny":true}]}""")!.components!;

        UnknownComponent unknown = Assert.IsType<UnknownComponent>(Assert.Single(parsed));
        Assert.Equal(99, (int)unknown.type!);
        Assert.True(unknown.data["shiny"].Value<bool>());
        Assert.Contains("\"shiny\":true", JsonConvert.SerializeObject(unknown));
    }

    [Fact]
    public void AllowedMentionsPresets()
    {
        Assert.Empty(AllowedMentions.None.parse);
        Assert.False(AllowedMentions.None.replied_user);
        Assert.DoesNotContain(AllowedMentions.Everyone, AllowedMentions.NoEveryone.parse);
        Assert.Contains(AllowedMentions.Everyone, AllowedMentions.All.parse);
    }

    [Fact]
    public void ModalChoiceComponentsRoundTrip()
    {
        ModalSubmit modal = new CordSharp.Builders.ModalBuilder().WithTitle("t").WithCustomId("m")
            .AddTextInput("Name", "name")
            .AddRadioGroup("Size", "size", [new ChoiceOption("Small", "s"), new ChoiceOption("Big", "b", @default: true)])
            .AddCheckboxGroup("Toppings", "top", [new ChoiceOption("Cheese", "c")], maxValues: 1, required: false)
            .AddCheckbox("Agree", "ok", defaultValue: false)
            .AddFileUpload("Pic", "pic", fileTypes: ["image", ".pdf"])
            .Build();

        JArray rows = JArray.FromObject(JObject.Parse(JsonConvert.SerializeObject(modal))["components"]!);
        Assert.Equal(new[] { 1, 18, 18, 18, 18 }, rows.Select(r => r["type"]!.Value<int>()));
        Assert.Equal(new[] { 21, 22, 23, 19 }, rows.Skip(1).Select(r => r["component"]!["type"]!.Value<int>()));
        Assert.True(rows[1]!["component"]!["options"]![1]!["default"]!.Value<bool>());
        Assert.Null(rows[1]!["component"]!["options"]![0]!["default"]);
        Assert.False(rows[3]!["component"]!["default"]!.Value<bool>());
        Assert.Equal(new[] { "image", ".pdf" }, rows[4]!["component"]!["file_types"]!.ToObject<string[]>());
    }

    [Fact]
    public void ModalChoiceSubmitFlattens()
    {
        InteractionData data = JsonConvert.DeserializeObject<InteractionData>("""
            {"custom_id":"m","components":[
              {"type":18,"component":{"type":21,"custom_id":"size","value":"b"}},
              {"type":18,"component":{"type":22,"custom_id":"top","values":["c","p"]}},
              {"type":18,"component":{"type":23,"custom_id":"ok","value":true}}]}
            """)!;

        List<MessageComponent> flat = data.GetFlattenComponents();

        Assert.Equal("b", Assert.IsType<RadioGroup>(flat[0]).value);
        Assert.Equal(new[] { "c", "p" }, Assert.IsType<CheckboxGroup>(flat[1]).values);
        Assert.True(Assert.IsType<Checkbox>(flat[2]).value);
    }
}
