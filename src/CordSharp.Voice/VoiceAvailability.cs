using System;
using CordSharp.Voice.LibSodium;
using CordSharp.Voice.Opus;

namespace CordSharp.Voice
{
    /// <summary>
    ///     Whether this host can run voice: it needs the native libsodium (packet encryption) and libopus (audio).
    ///     DAVE is managed code and always there. Probed once, on first use; the probe also initializes libsodium.
    /// </summary>
    public static class VoiceAvailability
    {
        private static readonly Lazy<string?> problem = new(Probe);

        public static bool IsAvailable => problem.Value == null;

        /// <summary>Why voice is not available, null when it is</summary>
        public static string? Problem => problem.Value;

        private static string? Probe()
        {
            try
            {
                Sodium_aead_aes256gcm.InitializeLibsodium();
                Sodium_aead_xchacha20poly1305.InitializeLibsodium();
            }
            catch (Exception ex)
            {
                return $"libsodium could not be loaded: {Inner(ex).Message}";
            }

            try
            {
                IntPtr encoder = Interop.OpusCreateEncoder(AudioFormat.Default);
                Interop.OpusDestroyEncoder(encoder);
            }
            catch (Exception ex)
            {
                return $"libopus could not be loaded: {Inner(ex).Message}";
            }

            return null;
        }

        /// <summary>A missing library surfaces as the type initializer failing, its inner exception says which</summary>
        private static Exception Inner(Exception ex)
        {
            return ex is TypeInitializationException { InnerException: not null } ? ex.InnerException : ex;
        }
    }
}
