using CordSharp;
using CordSharp.Voice.Dave;
using CordSharp.Voice.Gateway;
using CordSharp.Logging;
using Newtonsoft.Json.Linq;

namespace CordSharp.Tests.Dave;

/// <summary>
///     A bot alone in a DAVE call: Discord sends the external sender (op 25) and then nothing until a second member
///     joins, so the session must count as ready without a transition. Uses an op 25 recorded by CordSharp.LiveTests.
/// </summary>
public class DaveAloneTests
{
    private const ulong Self = 1_111_111_111_111_111_111;
    private const ulong Other = 2_222_222_222_222_222_222;

    private sealed class NoSequence : IDiscordClient
    {
        public int? GetSequenceNumber() => 0;
    }

    /// <summary>A recorded op 25 from the live vectors, null if none were recorded</summary>
    private static VoicePacket? RecordedExternalSender()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "Vectors", "Live");
        if (!Directory.Exists(dir))
        {
            return null;
        }

        string? raw = Directory.GetFiles(dir, "Voice.*.json")
            .SelectMany(f => JObject.Parse(File.ReadAllText(f))["voice"] ?? new JArray())
            .Where(v => (int?)v["op"] == 25)
            .Select(v => (string?)v["base64"])
            .FirstOrDefault();
        return raw == null ? null : VoicePacket.Decode(Convert.FromBase64String(raw));
    }

    /// <summary>The manager as VoiceNative sets it up after op 4 with DAVE on, on a gateway with no socket</summary>
    private static (DaveSessionManager Manager, Func<int> ReadyCount) Joined(params ulong[] others)
    {
        DiscordGateway gateway = new(new NoSequence(), NullDiscordLogger.Instance, null);
        DaveSessionManager manager = new(gateway, Self, 3_333_333_333_333_333_333, NullDiscordLogger.Instance);
        int ready = 0;
        manager.RegisterDaveReadyHandler((_, _) => Interlocked.Increment(ref ready));
        manager.GetOrCreateDecryptors(others);
        manager.HandleDaveProtocolInit(1);
        manager.GetOrCreateDecryptor(Self);
        return (manager, () => ready);
    }

    [Fact]
    public void AloneTheExternalSenderMakesTheSessionReadyInPassthrough()
    {
        VoicePacket? op25 = RecordedExternalSender();
        if (op25 == null)
        {
            return;
        }

        (DaveSessionManager manager, Func<int> ready) = Joined();
        using (manager)
        {
            Assert.Equal(0, ready());
            manager.OnBinaryMessage(op25);

            Assert.Equal(1, ready());
            Assert.False(manager.IsDisabled);
            // No group yet, so nothing can be encrypted; frames go out as they are until the first transition
            Assert.True(manager.Encryptor.IsInPassthroughMode);
        }
    }

    [Fact]
    public void WithAnotherMemberTheSessionWaitsForTheTransition()
    {
        VoicePacket? op25 = RecordedExternalSender();
        if (op25 == null)
        {
            return;
        }

        (DaveSessionManager manager, Func<int> ready) = Joined(Other);
        using (manager)
        {
            manager.OnBinaryMessage(op25);
            Assert.Equal(0, ready());
        }
    }
}
