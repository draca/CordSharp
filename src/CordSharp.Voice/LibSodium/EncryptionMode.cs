namespace CordSharp.Voice.LibSodium
{
    public enum EncryptionMode
    {
        plain,
        aead_xchacha20_poly1305_rtpsize,
        aead_aes256_gcm_rtpsize
    }
}