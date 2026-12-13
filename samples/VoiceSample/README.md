# Voice sample

A bot in one file (`Program.cs`) that uses CordSharp's voice:

- `/join` joins your voice channel and records what each person says, separately
- `/tone` plays a two second 440 Hz tone
- `/leave` leaves and writes one `<user id>.wav` per speaker

Voice calls are end-to-end encrypted (DAVE); the library does the key exchange and the frame encryption.

```sh
DISCORD_TOKEN=... dotnet run --project samples/VoiceSample
```

The commands are registered globally, so they can take a while to show up the first time. Linux needs libopus
(`apt install libopus-dev`, which has the `libopus.so` link); libsodium comes with the package.
