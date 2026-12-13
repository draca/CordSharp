// Public enums and stats for the managed DAVE implementation. They keep the names and values of the
// former libdave bindings (and their namespace) so callers did not need to change.

namespace CordSharp.Voice.Dave
{
    internal enum Codec
    {
        Unknown = 0,
        Opus = 1,
        VP8 = 2,
        VP9 = 3,
        H264 = 4,
        H265 = 5,
        AV1 = 6
    }

    internal enum EncryptorResultCode
    {
        Success = 0,
        EncryptionFailure = 1,
        MissingKeyRatchet = 2,
        MissingCryptor = 3,
        TooManyAttempts = 4
    }

    internal enum DecryptorResultCode
    {
        Success = 0,
        DecryptionFailure = 1,
        MissingKeyRatchet = 2,
        InvalidNonce = 3,
        MissingCryptor = 4
    }

    internal enum LoggingSeverity
    {
        Verbose = 0,
        Info = 1,
        Warning = 2,
        Error = 3,
        None = 4
    }

    internal enum MediaType
    {
        Audio = 0,
        Video = 1
    }

    internal struct EncryptorStats
    {
        public ulong PassThroughCount;
        public ulong EncryptSuccessCount;
        public ulong EncryptFailureCount;
        public ulong EncryptDuration;
        public ulong EncryptAttempts;
        public ulong EncryptMaxAttempts;
        public ulong EncryptMissingKeyCount;
    }

    internal struct DecryptorStats
    {
        public ulong PassThroughCount;
        public ulong DecryptSuccessCount;
        public ulong DecryptFailureCount;
        public ulong DecryptDuration;
        public ulong DecryptAttempts;
        public ulong DecryptMissingKeyCount;
        public ulong DecryptInvalidNonceCount;
    }
}
