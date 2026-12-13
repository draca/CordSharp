using System;
using System.Runtime.InteropServices;

namespace CordSharp.Voice.LibSodium
{
    /// <summary>Loads libsodium once for all its users (voice encryption, request signatures)</summary>
    internal static partial class Sodium
    {
        private const string SodiumLibraryName = "libsodium";

        private static volatile bool initialized;

        /// <summary>Safe to call any number of times and from any thread (sodium_init is)</summary>
        /// <exception cref="DllNotFoundException">libsodium is not installed</exception>
        public static void Initialize()
        {
            if (initialized)
            {
                return;
            }

            // sodium_init returns 1 when it was already initialized, only < 0 is a failure
            if (sodium_init() < 0)
            {
                throw new InvalidOperationException("Libsodium failed to initialize.");
            }

            initialized = true;
        }

        [LibraryImport(SodiumLibraryName)]
        private static partial int sodium_init();
    }
}
