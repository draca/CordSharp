using CordSharp.Builders;
using CordSharp.Collections;
using CordSharp.DiscordTypes.Gateway;
using CordSharp.DiscordTypes.RestTypes;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CordSharp.Tests.Types;

public class PresenceTests
{
    [Fact]
    public void DefaultPresenceHasEmptyActivityArray()
    {
        JObject json = JObject.FromObject(new Presence());

        Assert.Equal(JTokenType.Array, json["activities"]!.Type);
        Assert.Empty(json["activities"]!);
        Assert.Equal("online", json["status"]!.ToString());
    }

    [Fact]
    public void NullActivitiesBecomeEmptyArray()
    {
        JObject json = JObject.FromObject(new Presence(StatusTypes.idle, null));

        Assert.Equal(JTokenType.Array, json["activities"]!.Type);
    }

    [Fact]
    public void InvisibleIsSpelledTheWayDiscordExpects()
    {
        Assert.Equal("invisible", JObject.FromObject(new Presence(StatusTypes.invisible))["status"]!.ToString());
    }

    [Fact]
    public void CustomStatusActivity()
    {
        Presence presence = new(StatusTypes.online, [Activity.CustomStatus("Playing music")]);

        JToken activity = Assert.Single(JObject.FromObject(presence)["activities"]!);
        Assert.Equal(4, activity["type"]!.Value<int>());
        Assert.Equal("Playing music", activity["state"]!.ToString());
        Assert.Null(activity["url"]);
    }

    [Fact]
    public void SinceHoldsMillisecondTimestamps()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        Assert.Equal(now, JObject.FromObject(new Presence(StatusTypes.idle, since: now))["since"]!.Value<long>());
    }
}

public class MessageSerializationTests
{
    [Fact]
    public void InboundReplyHasReferenceAndReferencedMessage()
    {
        Message message = JsonConvert.DeserializeObject<Message>("""
            {"id":"3","channel_id":"5","content":"reply",
             "message_reference":{"message_id":"2","channel_id":"5","guild_id":"9"},
             "referenced_message":{"id":"2","channel_id":"5","content":"original"}}
            """)!;

        Assert.Equal(2UL, message.message_reference.message_id);
        Assert.Equal("original", message.referenced_message.content);
    }

    [Fact]
    public void NewMessageOmitsUnsetFields()
    {
        JObject json = JObject.FromObject(new Message(content: "hi"));

        Assert.Equal(["content"], json.Properties().Select(p => p.Name));
    }

    [Fact]
    public void MissingSnowflakeIsWrittenAsNull()
    {
        JObject json = JObject.FromObject(new MessageReference(message_id: 1));

        Assert.Equal("1", json["message_id"]!.ToString());
        Assert.Equal(JTokenType.Null, json["guild_id"]!.Type);
        Assert.Equal(JTokenType.Null, json["channel_id"]!.Type);
    }

    [Theory]
    [InlineData("\"123456789012345678\"", 123456789012345678UL)]
    [InlineData("123", 123UL)]
    public void SnowflakesReadFromStringOrNumber(string raw, ulong expected)
    {
        User user = JsonConvert.DeserializeObject<User>($$"""{"id":{{raw}},"username":"u"}""")!;

        Assert.Equal(expected, user.id);
    }

    [Fact]
    public void SnowflakesAreWrittenAsStrings()
    {
        Assert.Equal(JTokenType.String, JObject.FromObject(new User(123456789012345678, "u"))["id"]!.Type);
    }
}

public class EmojiTests
{
    [Fact]
    public void UnicodeEmojiIsUrlEncoded()
    {
        Assert.Equal("%F0%9F%91%8D", new Emoji(0, "👍").ToUrlEncode());
    }

    [Fact]
    public void CustomEmojiUsesNameAndId()
    {
        Assert.Equal("mana%3A9", new Emoji(9, "mana").ToUrlEncode());
        Assert.Equal("<:mana:9>", new Emoji(9, "mana").ToString());
    }
}

public class BuilderTests
{
    [Fact]
    public void EmbedBuilderMapsAllFields()
    {
        Embed embed = new EmbedBuilder
        {
            Title = "title", Url = "https://page", Description = "desc", Color = 0xFF0000,
            ImageUrl = "https://image", ThumbnailUrl = "https://thumb"
        }.AddField(f =>
        {
            f.Name = "n";
            f.Value = "v";
        }).Build();

        Assert.Equal("title", embed.title);
        Assert.Equal("https://page", embed.url);
        Assert.Equal("desc", embed.description);
        Assert.Equal(0xFF0000, embed.color);
        Assert.Equal("https://image", embed.image.url);
        Assert.Equal("https://thumb", embed.thumbnail.url);
        Assert.Equal("v", Assert.Single(embed.fields).Value);
    }

    [Fact]
    public void EmbedBuilderWithoutImagesLeavesThemNull()
    {
        Embed embed = new EmbedBuilder { Title = "t" }.Build();

        Assert.Null(embed.image);
        Assert.Null(embed.thumbnail);
    }

    [Fact]
    public void ButtonsAreSplitIntoRowsOfFive()
    {
        ComponentBuilder builder = new();
        for (int i = 0; i < 7; i++)
        {
            builder.WithButton($"b{i}", $"id{i}");
        }

        List<MessageComponent> rows = builder.Build();

        Assert.Equal(2, rows.Count);
        Assert.Equal(5, ((ActionRow)rows[0]).components.Count);
        Assert.Equal(2, ((ActionRow)rows[1]).components.Count);
    }

    [Fact]
    public void SelectMenuGetsItsOwnRow()
    {
        List<MessageComponent> rows = new ComponentBuilder()
            .WithButton("b", "id")
            .WithSelectMenu("menu", [new SelectMenuOptionBuilder("one", "1")])
            .Build();

        Assert.Equal(2, rows.Count);
        Assert.IsType<SelectMenu>(Assert.Single(((ActionRow)rows[1]).components));
    }

    [Fact]
    public void SlashCommandBuilderBuildsChatInputCommand()
    {
        ApplicationCommand command = new SlashCommandBuilder { Name = "ping", Description = "Pong" }.Build();

        Assert.Equal("ping", command.name);
        Assert.Equal(ApplicationCommandTypes.CHAT_INPUT, command.type);
    }
}

public class ConcurrentListTests
{
    [Fact]
    public void DropsOldestWhenFull()
    {
        ConcurrentList<int> list = new(3);
        for (int i = 1; i <= 5; i++)
        {
            list.Add(i);
        }

        Assert.Equal([3, 4, 5], list.ToArray());
    }

    [Fact]
    public void UnboundedByDefault()
    {
        ConcurrentList<int> list = new();
        for (int i = 0; i < 1000; i++)
        {
            list.Add(i);
        }

        Assert.Equal(1000, list.ToArray().Length);
    }

    [Fact]
    public void ConcurrentAddsAreNotLost()
    {
        ConcurrentList<int> list = new();

        Parallel.For(0, 10_000, i => list.Add(i));

        Assert.Equal(10_000, list.ToArray().Distinct().Count());
    }
}
