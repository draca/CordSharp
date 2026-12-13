using CordSharp.LiveTests.Framework;
using CordSharp.Builders;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.LiveTests.Suites;

/// <summary>
///     Tests where the tester (TesterUserId) does something in Discord: runs a slash command, clicks a button, reacts,
///     votes, types. Every prompt is posted in the scratch channel and printed on the console.
/// </summary>
[LiveSuite("Interactive", 10)]
public sealed class InteractiveTests
{
    private string commandName;

    private static bool From(LiveContext ctx, Interaction i)
    {
        return i.User?.id == ctx.Config.TesterUserId;
    }

    /// <summary>
    ///     Registers /livetest_RUNID with a "step" option that has autocomplete. Raw request because
    ///     ApplicationCommandOption has no autocomplete field.
    /// </summary>
    private async Task<string> CommandAsync(LiveContext ctx)
    {
        if (commandName != null)
        {
            return commandName;
        }

        if (!ctx.HasTester)
        {
            Check.Skip("no TesterUserId configured");
        }

        string name = $"livetest_{ctx.RunId}";
        Application app = Check.NotNull(await ctx.Rest.GetCurrentApplicationAsync(), "application");
        var created = await ctx.Rest.RequestAsync<ApplicationCommand>(HttpMethod.Post,
            $"/applications/{app.id}/guilds/{ctx.GuildId}/commands", new
            {
                name,
                description = "Live test command",
                type = 1,
                options = new object[]
                {
                    new { name = "step", description = "Which test step", type = 3, required = true, autocomplete = true }
                }
            });
        ApplicationCommand command = Check.Ok(created);
        ctx.Cleanup("interactive command", async () => await ctx.Rest.DeleteGuildCommandAsync(ctx.GuildId, command.id!.Value));
        commandName = name;
        return name;
    }

    private async Task<Interaction> RunCommandAsync(LiveContext ctx, string step)
    {
        string name = await CommandAsync(ctx);
        long mark = ctx.Events.Mark();
        await ctx.AskTesterAsync($"Run `/{name} step:{step}` (type the value, ignore the suggestions).");
        return await ctx.Events.WaitAsync<Interaction>(nameof(EventRecorder.InteractionReceived),
            i => From(ctx, i) && i.type == InteractionType.APPLICATION_COMMAND && i.data?.name == name &&
                 Option(i, "step") == step, ctx.InteractiveTimeout, mark);
    }

    private static string Option(Interaction i, string name)
    {
        return i.data?.options?.FirstOrDefault(o => o.name == name)?.value?.ToString();
    }

    [LiveTest("Slash command: respond, get/edit original, ephemeral + file follow-ups, delete", Interactive = true)]
    public async Task SlashCommand(LiveContext ctx)
    {
        Interaction i = await RunCommandAsync(ctx, "respond");
        Check.True(await i.RespondAsync("Responded by the live tests"), "RespondAsync returned false");
        Check.True(i.app_permissions != null, "app_permissions missing");
        Check.NotNull(i.locale, "locale");

        Message original = Check.NotNull(await i.GetOriginalResponseAsync(), "GetOriginalResponse");
        Check.Equal("Responded by the live tests", original.content, "original content");
        Check.True(await i.EditOriginalInteractionResponse("Edited by the live tests"), "edit original failed");

        Message ephemeral = Check.NotNull(await i.FollowupAsync("Ephemeral follow-up", true), "ephemeral follow-up");
        Check.True(ephemeral.HasFlag(MessageFlags.EPHEMERAL), "follow-up is not ephemeral");
        Check.True(await i.EditFollowupAsync(ephemeral.id!.Value, "Ephemeral follow-up (edited)"), "EditFollowup failed");
        Check.True(await i.DeleteFollowupAsync(ephemeral.id.Value), "DeleteFollowup failed");

        byte[] file = TestAssets.Text("follow-up file");
        Message withFile = Check.NotNull(await i.FollowupAsync("Follow-up with a file",
            files: new List<Attachment> { new(0, "followup.txt", null, file.Length, file) }), "file follow-up");
        Check.Equal(1, withFile.attachments?.Count ?? 0, "follow-up attachment");

        await i.DeleteOriginalResponseAsync();
        await Task.Delay(1000);
        Check.True(await i.GetOriginalResponseAsync() == null, "original response still exists after delete");
    }

    [LiveTest("Slash command: public defer, then edit the original", Interactive = true)]
    public async Task Defer(LiveContext ctx)
    {
        Interaction i = await RunCommandAsync(ctx, "defer");
        Check.True(await i.DeferAsync(false), "DeferAsync returned false");
        await Task.Delay(3000);
        Check.True(await i.EditOriginalInteractionResponse("Finished after a 3 s defer"), "edit after defer failed");
        Message original = Check.NotNull(await i.GetOriginalResponseAsync(), "original after defer");
        Check.True(!original.HasFlag(MessageFlags.EPHEMERAL), "public defer turned ephemeral");
    }

    [LiveTest("Slash command: response with ?with_response=true", Interactive = true)]
    public async Task ResponseWithResult(LiveContext ctx)
    {
        Interaction i = await RunCommandAsync(ctx, "result");
        InteractionCallbackResponse result = Check.NotNull(await i.InteractionResponseWithResultAsync(
            new InteractionResponse(InteractionCallbackType.CHANNEL_MESSAGE_WITH_SOURCE,
                new InteractionCallbackData(content: "Response with result"))), "callback response");
        Check.Equal(i.id, result.interaction.id, "callback interaction id");
        Check.Equal("Response with result", result.resource?.message?.content, "callback message content");
    }

    [LiveTest("Autocomplete suggestions, then the picked value arrives", Interactive = true)]
    public async Task Autocomplete(LiveContext ctx)
    {
        string name = await CommandAsync(ctx);
        long mark = ctx.Events.Mark();
        await ctx.AskTesterAsync($"Type `/{name} step:` and pick the suggestion **picked-from-autocomplete**, then send.");
        Interaction auto = await ctx.Events.WaitAsync<Interaction>(nameof(EventRecorder.InteractionReceived),
            i => From(ctx, i) && i.type == InteractionType.APPLICATION_COMMAND_AUTOCOMPLETE, ctx.InteractiveTimeout, mark);
        Check.True(await auto.AutocompleteAsync(new List<CommandOptionChoice>
        {
            new("picked-from-autocomplete", "picked-from-autocomplete"),
            new("another choice", "another")
        }), "AutocompleteAsync returned false");

        Interaction command = await ctx.Events.WaitAsync<Interaction>(nameof(EventRecorder.InteractionReceived),
            i => From(ctx, i) && i.type == InteractionType.APPLICATION_COMMAND &&
                 Option(i, "step") == "picked-from-autocomplete", ctx.InteractiveTimeout, mark);
        Check.True(await command.RespondAsync("Autocomplete worked", true), "respond failed");
    }

    [LiveTest("Modal: open, submit, read the text input", Interactive = true)]
    public async Task Modal(LiveContext ctx)
    {
        Interaction i = await RunCommandAsync(ctx, "modal");
        string modalId = $"lt_modal_{ctx.RunId}";
        ModalSubmit modal = new ModalBuilder().WithTitle("Live test").WithCustomId(modalId)
            .AddTextInput("Type anything", "lt_text", placeholder: "hello").Build();
        long mark = ctx.Events.Mark();
        Check.True(await i.RespondWithModalAsync(modal), "RespondWithModalAsync returned false");
        Console.WriteLine("      >> Fill in the modal and submit it.");

        Interaction submit = await ctx.Events.WaitAsync<Interaction>(nameof(EventRecorder.InteractionReceived),
            x => From(ctx, x) && x.type == InteractionType.MODAL_SUBMIT && x.data?.custom_id == modalId,
            ctx.InteractiveTimeout, mark);
        string value = submit.data.GetFlattenComponents().OfType<TextInput>()
            .FirstOrDefault(t => t.custom_id == "lt_text")?.value;
        Check.True(!string.IsNullOrEmpty(value), "no value for the text input");
        Check.True(await submit.RespondAsync($"You typed: {value}", true), "respond to modal failed");
    }

    [LiveTest("Buttons: UPDATE_MESSAGE on one click, DEFERRED_UPDATE_MESSAGE on the next", Interactive = true)]
    public async Task Buttons(LiveContext ctx)
    {
        if (!ctx.HasTester)
        {
            Check.Skip("no TesterUserId configured");
        }

        string a = $"lt_a_{ctx.RunId}", b = $"lt_b_{ctx.RunId}";
        List<MessageComponent> components = new ComponentBuilder().WithButton("A", a).WithButton("B", b).Build();
        Message message = Check.Ok(await ctx.Rest.SendMessageAsync(ctx.Channel.id,
            new Message(content: "Buttons test", components: components)));

        long mark = ctx.Events.Mark();
        await ctx.AskTesterAsync("Click **A** on the message above.");
        Interaction clickA = await ctx.Events.WaitAsync<Interaction>(nameof(EventRecorder.InteractionReceived),
            i => From(ctx, i) && i.type == InteractionType.MESSAGE_COMPONENT && i.data?.custom_id == a,
            ctx.InteractiveTimeout, mark);
        Check.Equal(message.id, clickA.message?.id, "clicked message id");
        Check.True(await clickA.UpdateMessageAsync("A was clicked, now click **B**", components: components),
            "UpdateMessageAsync returned false");

        Interaction clickB = await ctx.Events.WaitAsync<Interaction>(nameof(EventRecorder.InteractionReceived),
            i => From(ctx, i) && i.type == InteractionType.MESSAGE_COMPONENT && i.data?.custom_id == b,
            ctx.InteractiveTimeout, mark);
        Check.True(await clickB.DeferUpdateAsync(), "DeferUpdateAsync returned false");
        Check.True(await clickB.EditOriginalInteractionResponse("Both buttons worked", components: new List<MessageComponent>()),
            "edit after deferred update failed");
    }

    [LiveTest("String select menu", Interactive = true)]
    public async Task SelectMenu(LiveContext ctx)
    {
        if (!ctx.HasTester)
        {
            Check.Skip("no TesterUserId configured");
        }

        string id = $"lt_select_{ctx.RunId}";
        await ctx.Rest.SendMessageAsync(ctx.Channel.id, new Message(content: "Select test",
            components: new ComponentBuilder().WithSelectMenu(id,
                new List<SelectMenuOptionBuilder> { new("Apple", "apple"), new("Banana", "banana") }).Build()));
        long mark = ctx.Events.Mark();
        await ctx.AskTesterAsync("Pick **Banana** in the menu above.");
        Interaction pick = await ctx.Events.WaitAsync<Interaction>(nameof(EventRecorder.InteractionReceived),
            i => From(ctx, i) && i.data?.custom_id == id, ctx.InteractiveTimeout, mark);
        Check.Equal("banana", pick.data.values?.FirstOrDefault(), "selected value");
        Check.True(await pick.RespondAsync("Got banana", true), "respond failed");
    }

    [LiveTest("A user's reaction arrives with user id and member", Interactive = true)]
    public async Task UserReaction(LiveContext ctx)
    {
        Message message = await ctx.SendAsync("React to this message with 👍");
        long mark = ctx.Events.Mark();
        await ctx.AskTesterAsync("React with 👍 to the message above, then remove the reaction.");
        MessageReactionAdd added = await ctx.Events.WaitAsync<MessageReactionAdd>(nameof(EventRecorder.ReactionAdded),
            r => r.message_id == message.id && r.user_id == ctx.Config.TesterUserId, ctx.InteractiveTimeout, mark);
        Check.NotNull(added.member, "member on a guild reaction");
        Check.Equal(ctx.Me.id, added.message_author_id ?? 0, "message_author_id");
        await ctx.Events.WaitAsync<MessageReactionRemove>(nameof(EventRecorder.ReactionRemoved),
            r => r.message_id == message.id && r.user_id == ctx.Config.TesterUserId, ctx.InteractiveTimeout, mark);
    }

    [LiveTest("Poll vote events and answer voters", Interactive = true)]
    public async Task PollVote(LiveContext ctx)
    {
        if (!ctx.HasTester)
        {
            Check.Skip("no TesterUserId configured");
        }

        Message poll = Check.Ok(await ctx.Rest.SendMessageAsync(ctx.Channel.id,
            new Message { poll = Poll.Create("Live test vote", new[] { "Red", "Blue" }, 1) }));
        long mark = ctx.Events.Mark();
        await ctx.AskTesterAsync("Vote **Blue** in the poll above.");
        PollVote vote = await ctx.Events.WaitAsync<PollVote>(nameof(EventRecorder.PollVoteAdded),
            v => v.message_id == poll.id && v.user_id == ctx.Config.TesterUserId, ctx.InteractiveTimeout, mark);
        List<User> voters = await ctx.Rest.GetAnswerVotersAsync(ctx.Channel.id, poll.id!.Value, vote.answer_id);
        Check.True(voters.Any(u => u.id == ctx.Config.TesterUserId), "tester not in answer voters");
    }

    [LiveTest("A user's message: typing, content (MESSAGE_CONTENT intent), edit, delete", Interactive = true)]
    public async Task UserMessage(LiveContext ctx)
    {
        long mark = ctx.Events.Mark();
        string word = $"hello{ctx.RunId[^4..]}";
        await ctx.AskTesterAsync($"Send a message containing `{word}`, then edit it, then delete it.");
        await ctx.Events.WaitAsync<TypingStart>(nameof(EventRecorder.TypingStarted),
            t => t.user_id == ctx.Config.TesterUserId, ctx.InteractiveTimeout, mark);
        Message m = await ctx.Events.WaitAsync<Message>(nameof(EventRecorder.MessageReceived),
            x => x.author?.id == ctx.Config.TesterUserId && x.content?.Contains(word) == true, ctx.InteractiveTimeout,
            mark);
        Check.NotNull(m.member, "member on a guild message");
        await ctx.Events.WaitAsync<Message>(nameof(EventRecorder.MessageUpdated),
            x => x.id == m.id && x.edited_timestamp != null, ctx.InteractiveTimeout, mark);
        await ctx.Events.WaitAsync<MessageDelete>(nameof(EventRecorder.MessageDeleted),
            x => x.id == m.id, ctx.InteractiveTimeout, mark);
    }

    [LiveTest("DM: the bot DMs the tester, the tester's reply arrives", Interactive = true)]
    public async Task DirectMessageReply(LiveContext ctx)
    {
        if (!ctx.HasTester)
        {
            Check.Skip("no TesterUserId configured");
        }

        Message dm = Check.Ok(await ctx.Rest.SendDmMessageAsync(ctx.Config.TesterUserId,
            new Message(content: "Live test: reply to this DM with anything.")));
        long mark = ctx.Events.Mark();
        await ctx.AskTesterAsync("Reply to the DM the bot just sent you.");
        Message reply = await ctx.Events.WaitAsync<Message>(nameof(EventRecorder.MessageReceived),
            x => x.author?.id == ctx.Config.TesterUserId && x.channel_id == dm.channel_id, ctx.InteractiveTimeout, mark);
        Check.True(reply.guild_id == null, "DM reply has a guild_id");
        Check.True(!string.IsNullOrEmpty(reply.content), "DM content empty");
    }
}
