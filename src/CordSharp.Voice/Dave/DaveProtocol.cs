using CordSharp.Logging;

namespace CordSharp.Voice.Dave
{
    /// <summary>
    ///     Entry point of the managed DAVE (Discord Audio &amp; Video End-to-End Encryption) implementation.
    ///     This is a C# port of Discord's libdave and the parts of Cisco's mlspp it uses; all cryptography
    ///     comes from System.Security.Cryptography, so no native library is needed.
    /// </summary>
    internal static class DaveProtocol
    {
        internal const ushort MaxSupportedProtocolVersionValue = 1;

        /// <summary>The initial transition id.</summary>
        public const ushort InitTransitionId = 0;

        /// <summary>The protocol version representing dave e2ee being disabled.</summary>
        public const ushort DisabledProtocolVersion = 0;

        /// <summary>The expected epoch of a new MLS group.</summary>
        public const ulong MLSNewGroupExpectedEpoch = 1;

        /// <summary>The max supported DAVE protocol version.</summary>
        public static ushort MaxSupportedProtocolVersion => MaxSupportedProtocolVersionValue;

        /// <summary>DAVE is implemented in managed code, so it is always available.</summary>
        public static bool CheckAvailability()
        {
            return true;
        }

        public static DaveSession CreateSession(IDiscordLogger? logger)
        {
            return new DaveSession(new DaveLogger(logger));
        }

        public static DaveDecryptor CreateDecryptor(IDiscordLogger? logger)
        {
            return new DaveDecryptor(new DaveLogger(logger));
        }

        public static DaveEncryptor CreateEncryptor(IDiscordLogger? logger)
        {
            return new DaveEncryptor(new DaveLogger(logger));
        }
    }
}
