using System;
using CordSharp.Voice.Dave.Mls;

namespace CordSharp.Voice.Dave
{
    /// <summary>
    ///     Per-sender media key ratchet for one MLS epoch (libdave MlsKeyRatchet). Keys for each generation come
    ///     from an MLS hash ratchet seeded with the sender's exported base secret.
    /// </summary>
    internal sealed class DaveKeyRatchet : IDisposable
    {
        private readonly object _lock = new();
        private readonly DaveLogger _log;
        private readonly HashRatchet _ratchet;

        internal DaveKeyRatchet(byte[] baseSecret, DaveLogger log)
        {
            _log = log;
            _ratchet = new HashRatchet(baseSecret, FrameConstants.KeyBytes, FrameConstants.NonceBytes);
            DomainIdentity = baseSecret;
        }

        /// <summary>The base secret, which identifies the (epoch, user) key domain.</summary>
        internal byte[] DomainIdentity { get; }

        public void Dispose()
        {
        }

        /// <summary>Returns the key for a generation, or null if it has already been erased.</summary>
        internal byte[]? GetKey(uint generation)
        {
            lock (_lock)
            {
                try
                {
                    return _ratchet.GetKey(generation);
                }
                catch (MlsException e)
                {
                    _log.Log(LoggingSeverity.Error,
                        $"Failed to retrieve key for generation {generation}: {e.Message}");
                    return null;
                }
            }
        }

        internal void DeleteKey(uint generation)
        {
            lock (_lock)
            {
                _ratchet.Erase(generation);
            }
        }
    }
}
