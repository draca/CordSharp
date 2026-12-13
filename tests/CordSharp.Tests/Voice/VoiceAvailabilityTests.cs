using CordSharp.Voice;
using Xunit;

namespace CordSharp.Tests.Voice;

public class VoiceAvailabilityTests
{
    /// <summary>The test host has libsodium and libopus (the Opus tests need them), the probe must find them</summary>
    [Fact]
    public void ProbeFindsTheNativeLibraries()
    {
        Assert.Null(VoiceAvailability.Problem);
        Assert.True(VoiceAvailability.IsAvailable);
    }
}
