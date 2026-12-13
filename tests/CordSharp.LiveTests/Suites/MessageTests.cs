using CordSharp.LiveTests.Framework;
using CordSharp.Builders;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.LiveTests.Suites;

[LiveSuite("Messages", 2)]
public sealed class MessageTests
{
    private static readonly Emoji ThumbsUp = new(0, "👍");
    private static readonly Emoji Heart = new(0, "❤️");

    [LiveTest("Send a message and receive MESSAGE_CREATE")]
    public async Task SendAndReceive(LiveContext ctx)
    {
        Message sent = await ctx.SendAsync($"hello from run {ctx.RunId}");
        Check.Equal(ctx.Me.id, sent.author.id, "author");
        Message received = await ctx.Events.WaitAsync<Message>(nameof(EventRecorder.MessageReceived),
            m => m.id == sent.id);
        Check.Equal(sent.content, received.content, "content via gateway");
        Check.Equal(ctx.GuildId, received.guild_id ?? 0, "guild_id via gateway");
    }

    [LiveTest("Edit a message and receive MESSAGE_UPDATE")]
    public async Task Edit(LiveContext ctx)
    {
        Message sent = await ctx.SendAsync("before edit");
        sent.content = "after edit";
        Message edited = Check.Ok(await ctx.Rest.ModifyMessageAsync(sent));
        Check.Equal("after edit", edited.content, "edited content");
        Check.NotNull(edited.edited_timestamp, "edited_timestamp");
        await ctx.Events.WaitAsync<Message>(nameof(EventRecorder.MessageUpdated),
            m => m.id == sent.id && m.content == "after edit");
    }

    [LiveTest("Reply with message_reference")]
    public async Task Reply(LiveContext ctx)
    {
        Message original = await ctx.SendAsync("reply target");
        Message reply = Check.Ok(await ctx.Rest.SendMessageAsync(ctx.Channel.id, new Message(content: "a reply",
            messageReference: new MessageReference(original.id, ctx.GuildId, ctx.Channel.id))));
        Check.Equal(original.id, reply.message_reference?.message_id, "message_reference.message_id");
        Check.Equal(original.id, reply.referenced_message?.id, "referenced_message.id");
    }

    [LiveTest("Embed with title, description, colour and fields")]
    public async Task Embed(LiveContext ctx)
    {
        EmbedBuilder builder = new()
        {
            Title = "Live test embed",
            Description = "Built with EmbedBuilder",
            Color = 0x5865F2,
            Url = "https://discord.com"
        };
        builder.AddField(f =>
        {
            f.Name = "field";
            f.Value = "value";
            f.IsInline = true;
        });
        Message sent = Check.Ok(await ctx.Rest.SendMessageAsync(ctx.Channel.id,
            new Message(embeds: new List<Embed> { builder.Build() })));
        Embed e = Check.NotNull(sent.embeds?.FirstOrDefault(), "embed");
        Check.Equal("Live test embed", e.title, "title");
        Check.Equal("https://discord.com", e.url, "url");
        Check.Equal(1, e.fields?.Count ?? 0, "field count");
    }

    [LiveTest("Upload two attachments (multipart with payload_json)")]
    public async Task Attachments(LiveContext ctx)
    {
        byte[] text = TestAssets.Text("live test attachment\n");
        byte[] png = TestAssets.Png(64, 64, 30, 180, 90);
        Message message = new(content: "with files", attachments: new List<Attachment>
        {
            new(0, "notes.txt", null, text.Length, text),
            new(1, "image.png", null, png.Length, png)
        });
        Message sent = Check.Ok(await ctx.Rest.SendMessageAsync(ctx.Channel.id, message));
        Check.Equal("with files", sent.content, "content next to files");
        Check.Equal(2, sent.attachments?.Count ?? 0, "attachment count");
        Check.True(sent.attachments.Any(a => a.filename == "notes.txt" && a.size == text.Length),
            "notes.txt missing or wrong size");
    }

    [LiveTest("Default allowed_mentions never pings @everyone")]
    public async Task AllowedMentionsDefault(LiveContext ctx)
    {
        Message sent = await ctx.SendAsync("@everyone this must not ping");
        Check.True(sent.mention_everyone != true, "mention_everyone was true");
    }

    [LiveTest("Get a message and page history with before/after/around")]
    public async Task History(LiveContext ctx)
    {
        Channel channel = await ctx.CreateChannelAsync("history");
        Message a = await ctx.SendAsync("1", channel.id);
        Message b = await ctx.SendAsync("2", channel.id);
        Message c = await ctx.SendAsync("3", channel.id);

        Message got = Check.Ok(await ctx.Rest.GetMessageAsync(channel.id, b.id!.Value));
        Check.Equal("2", got.content, "GetMessage content");

        List<Message> before = Check.Ok(await ctx.Rest.GetMessagesAsync(channel.id, 10, before: c.id));
        Check.Equal("2,1", string.Join(",", before.Select(m => m.content)), "before");
        List<Message> after = Check.Ok(await ctx.Rest.GetMessagesAsync(channel.id, 10, after: a.id));
        Check.True(after.Select(m => m.content).OrderBy(x => x).SequenceEqual(new[] { "2", "3" }), "after");
        List<Message> around = Check.Ok(await ctx.Rest.GetMessagesAsync(channel.id, 3, around: b.id));
        Check.Equal(3, around.Count, "around count");

        Message cached = Check.NotNull(await ctx.Client.GetMessageAsync(channel.id, c.id!.Value), "client.GetMessageAsync");
        Check.Equal("3", cached.content, "cached content");
    }

    [LiveTest("Pin, list pins (CHANNEL_PINS_UPDATE), unpin")]
    public async Task Pins(LiveContext ctx)
    {
        Message sent = await ctx.SendAsync("pin me");
        long mark = ctx.Events.Mark();
        Check.Ok(await ctx.Rest.PinMessageAsync(ctx.Channel.id, sent.id!.Value));
        await ctx.Events.WaitAsync<ChannelPinsUpdate>(nameof(EventRecorder.ChannelPinsUpdated),
            p => p.channel_id == ctx.Channel.id, since: mark);
        ChannelPinResponce pins = Check.NotNull(await ctx.Rest.GetPinsAsync(ctx.Channel.id), "pins");
        Check.True(pins.items.Any(p => p.message.id == sent.id), "pinned message not listed");
        Check.Ok(await ctx.Rest.UnpinMessageAsync(ctx.Channel.id, sent.id.Value));
        pins = await ctx.Rest.GetPinsAsync(ctx.Channel.id);
        Check.True(pins.items.All(p => p.message.id != sent.id), "message still pinned");
    }

    [LiveTest("Reactions: add, list, remove own, clear emoji, clear all, with events")]
    public async Task Reactions(LiveContext ctx)
    {
        Message sent = await ctx.SendAsync("react here");
        ulong ch = ctx.Channel.id, id = sent.id!.Value;

        Check.Ok(await ctx.Rest.CreateReactionAsync(ch, id, ThumbsUp));
        MessageReactionAdd added = await ctx.Events.WaitAsync<MessageReactionAdd>(nameof(EventRecorder.ReactionAdded),
            r => r.message_id == id);
        Check.Equal(ctx.Me.id, added.user_id, "reaction user");
        Check.Equal("👍", added.emoji.name, "reaction emoji");

        List<User> users = Check.NotNull(await ctx.Rest.GetReactionsAsync(ch, id, ThumbsUp), "GetReactions");
        Check.True(users.Any(u => u.id == ctx.Me.id), "bot not in reaction list");

        Check.Ok(await ctx.Rest.DeleteOwnReactionAsync(ch, id, ThumbsUp));
        await ctx.Events.WaitAsync<MessageReactionRemove>(nameof(EventRecorder.ReactionRemoved),
            r => r.message_id == id);

        Check.Ok(await ctx.Rest.CreateReactionAsync(ch, id, ThumbsUp));
        Check.Ok(await ctx.Rest.CreateReactionAsync(ch, id, Heart));
        Check.Ok(await ctx.Rest.DeleteAllReactionsForEmojiAsync(ch, id, ThumbsUp));
        await ctx.Events.WaitAsync<MessageReactionClear>(nameof(EventRecorder.ReactionEmojiCleared),
            r => r.message_id == id);
        Check.Ok(await ctx.Rest.DeleteAllReactionsAsync(ch, id));
        await ctx.Events.WaitAsync<MessageReactionClear>(nameof(EventRecorder.ReactionsCleared),
            r => r.message_id == id);

        Message after = Check.Ok(await ctx.Rest.GetMessageAsync(ch, id));
        Check.True(after.reactions == null || after.reactions.Count == 0, "reactions left after clear");
    }

    [LiveTest("Typing indicator")]
    public async Task Typing(LiveContext ctx)
    {
        Check.Ok(await ctx.Rest.TriggerTypingIndicatorAsync(ctx.Channel.id));
    }

    [LiveTest("Delete a message (MESSAGE_DELETE)")]
    public async Task Delete(LiveContext ctx)
    {
        Message sent = await ctx.SendAsync("delete me");
        Check.Ok(await ctx.Rest.DeleteMessageAsync(ctx.Channel.id, sent.id!.Value, "live test"));
        await ctx.Events.WaitAsync<MessageDelete>(nameof(EventRecorder.MessageDeleted), d => d.id == sent.id);
    }

    [LiveTest("Bulk delete (MESSAGE_DELETE_BULK)")]
    public async Task BulkDelete(LiveContext ctx)
    {
        List<ulong> ids = new();
        for (int i = 0; i < 3; i++)
        {
            ids.Add((await ctx.SendAsync($"bulk {i}")).id!.Value);
        }

        MessageBulkDelete payload = new();
        payload.messages.AddRange(ids);
        Check.Ok(await ctx.Rest.DeleteBulkMessageAsync(ctx.Channel.id, payload));
        MessageDeleteBulk deleted = await ctx.Events.WaitAsync<MessageDeleteBulk>(
            nameof(EventRecorder.MessagesBulkDeleted), d => d.ids.Intersect(ids).Any());
        Check.True(ids.All(deleted.ids.Contains), "not all ids in MESSAGE_DELETE_BULK");
    }

    [LiveTest("Poll: create, read voters, end")]
    public async Task Poll(LiveContext ctx)
    {
        Message message = new() { poll = CordSharp.DiscordTypes.RestTypes.Poll.Create("Live test?", new[] { "Yes", "No" }, 1) };
        Message sent = Check.Ok(await ctx.Rest.SendMessageAsync(ctx.Channel.id, message));
        Check.NotNull(sent.poll, "poll on sent message");
        Check.Equal(2, sent.poll.answers.Count, "answer count");
        int answerId = sent.poll.answers[0].answer_id ?? 1;
        List<User> voters = Check.NotNull(await ctx.Rest.GetAnswerVotersAsync(ctx.Channel.id, sent.id!.Value, answerId),
            "voters");
        Check.Equal(0, voters.Count, "voters on a new poll");
        Message ended = Check.Ok(await ctx.Rest.EndPollAsync(ctx.Channel.id, sent.id.Value));
        Check.NotNull(ended.poll, "poll after end");
    }

    [LiveTest("Legacy components: button and string select")]
    public async Task LegacyComponents(LiveContext ctx)
    {
        List<MessageComponent> components = new ComponentBuilder()
            .WithButton("Click", "lt_button")
            .WithSelectMenu("lt_select", new List<SelectMenuOptionBuilder> { new("One", "1"), new("Two", "2") })
            .Build();
        Message sent = Check.Ok(await ctx.Rest.SendMessageAsync(ctx.Channel.id,
            new Message(content: "components", components: components)));
        Check.True(sent.components is { Count: > 0 }, "no components on sent message");
    }

    [LiveTest("Components V2: container, text, separator")]
    public async Task ComponentsV2(LiveContext ctx)
    {
        Message message = new(components: new List<MessageComponent>
        {
            new Container(new List<MessageComponent>
            {
                new TextDisplay("## Components V2"),
                new Separator(true),
                new TextDisplay($"run {ctx.RunId}")
            }, 0x57F287)
        }) { flags = (int)MessageFlags.IS_COMPONENTS_V2 };
        Message sent = Check.Ok(await ctx.Rest.SendMessageAsync(ctx.Channel.id, message));
        Check.True(sent.HasFlag(MessageFlags.IS_COMPONENTS_V2), "IS_COMPONENTS_V2 flag missing");
        Check.True(sent.components?.FirstOrDefault() is Container, "first component is not a Container");
    }

    [LiveTest("Forward a message (message_snapshots)")]
    public async Task Forward(LiveContext ctx)
    {
        Channel target = await ctx.CreateChannelAsync("forward");
        Message original = await ctx.SendAsync("forward me");
        Message forwarded = Check.Ok(await ctx.Rest.ForwardMessageAsync(target.id, ctx.Channel.id, original.id!.Value));
        Check.True(forwarded.message_snapshots is { Count: > 0 }, "no message_snapshots");
    }

    [LiveTest("Announcement channel: crosspost and follow (needs a Community guild)")]
    public async Task Announcement(LiveContext ctx)
    {
        ChannelCreate create = new(ctx.Name("news"), ChannelType.GUILD_ANNOUNCEMENT) { parent_id = ctx.Category.id };
        var response = await ctx.Rest.CreateGuildChannelAsync(ctx.GuildId, create, "live test");
        Check.SkipIfUnsupported(response.Response, "announcement channels", 50024, 50035);
        Channel news = Check.Ok(response);
        ctx.Cleanup("news channel", async () => await ctx.Rest.DeleteChannelAsync(news.id));

        Message sent = await ctx.SendAsync("announcement", news.id);
        Message crossposted = Check.Ok(await ctx.Rest.CrosspostMessageAsync(news.id, sent.id!.Value));
        Check.True(crossposted.HasFlag(MessageFlags.CROSSPOSTED), "CROSSPOSTED flag missing");

        FollowedChannel follow = Check.Ok(await ctx.Rest.FollowAnnouncementChannelAsync(news.id, ctx.Channel.id));
        Check.NotNull(follow, "followed channel");
        // Following creates a webhook in the target channel; it goes away with the channel.
    }

    [LiveTest("DM the tester (opens the DM channel)")]
    public async Task DirectMessage(LiveContext ctx)
    {
        if (!ctx.HasTester)
        {
            Check.Skip("no TesterUserId configured");
        }

        Message dm = Check.Ok(await ctx.Rest.SendDmMessageAsync(ctx.Config.TesterUserId,
            new Message(content: $"Live test DM from run {ctx.RunId}. You can ignore this.")));
        Check.True(dm.guild_id == null, "DM has a guild_id");
    }
}
