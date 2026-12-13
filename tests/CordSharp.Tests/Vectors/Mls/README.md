# MLS test vectors (RFC 9420)

The official interop test vectors of the IETF MLS working group, from
[mlswg/mls-implementations](https://github.com/mlswg/mls-implementations/tree/89134d5de0222bd99598ba5849003d2e85e63116/test-vectors)
at commit `89134d5` (2025-11-30). Format and checks are in that repository's `test-vectors.md`.

Only the cases for cipher suite 2 (`MLS_128_DHKEMP256_AES128GCM_SHA256_P256`) are kept, the one DAVE uses;
`tree-math.json` has no cipher suite and is complete. `Dave/MlsRfcVectorTests.cs` runs them.

Left out, because DAVE doesn't use the feature: `message-protection.json` (PrivateMessage) and
`passive-client-handling-commit.json` (every case uses PSKs); the `passive-client-welcome` cases with
`external_psks` are skipped. The secret tree is tested only for the application keys, which DAVE's media key ratchet
is built on.

To update: download the files at a newer commit, keep the `"cipher_suite": 2` entries, and change the commit above.
