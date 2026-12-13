using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace CordSharp.LiveTests.Framework;

/// <summary>Files the tests upload, generated in memory so the repo doesn't need binary fixtures</summary>
public static class TestAssets
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>A solid colour RGB PNG</summary>
    public static byte[] Png(int width, int height, byte r, byte g, byte b)
    {
        using MemoryStream raw = new();
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte(0); // filter: none
            for (int x = 0; x < width; x++)
            {
                // A diagonal stripe so it isn't one flat colour
                bool stripe = (x + y) / 8 % 2 == 0;
                raw.WriteByte(stripe ? r : (byte)(255 - r));
                raw.WriteByte(stripe ? g : (byte)(255 - g));
                raw.WriteByte(stripe ? b : (byte)(255 - b));
            }
        }

        using MemoryStream idat = new();
        using (ZLibStream z = new(idat, CompressionLevel.Optimal, true))
        {
            raw.Position = 0;
            raw.CopyTo(z);
        }

        using MemoryStream png = new();
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // colour type RGB
        WriteChunk(png, "IHDR", ihdr);
        WriteChunk(png, "IDAT", idat.ToArray());
        WriteChunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    /// <summary>Writes a PNG to a temp file (for endpoints that take a path) and deletes it on exit</summary>
    public static string PngFile(int width, int height, byte r = 200, byte g = 60, byte b = 160)
    {
        string path = Path.Combine(Path.GetTempPath(), $"livetest-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, Png(width, height, r, g, b));
        AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDelete(path);
        return path;
    }

    public static byte[] Text(string content)
    {
        return Encoding.UTF8.GetBytes(content);
    }

    /// <summary>48 kHz 16-bit stereo PCM: a sine tone, what VoiceClient.SendVoice expects</summary>
    public static MemoryStream SineWavePcm(double seconds, double frequency = 440, double volume = 0.2)
    {
        const int rate = 48000;
        int samples = (int)(rate * seconds);
        byte[] data = new byte[samples * 4];
        for (int i = 0; i < samples; i++)
        {
            short value = (short)(Math.Sin(2 * Math.PI * frequency * i / rate) * short.MaxValue * volume);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 4), value);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 4 + 2), value);
        }

        return new MemoryStream(data);
    }

    /// <summary>
    ///     Discord takes soundboard sounds up to 512 KB and 5.2 s. A longer file is cut to a 5 s mono 64 kbit/s mp3 in
    ///     the temp directory with ffmpeg; the original is left alone.
    /// </summary>
    public static async Task<string> SoundboardClipAsync(string source)
    {
        const long maxBytes = 512 * 1024;
        if (new FileInfo(source).Length <= maxBytes && Path.GetExtension(source) is ".mp3" or ".ogg"
            && await DurationSecondsAsync(source) is <= 5.2)
        {
            return source;
        }

        string clip = Path.Combine(Path.GetTempPath(), $"livetest-{Guid.NewGuid():N}.mp3");
        System.Diagnostics.ProcessStartInfo psi = new("ffmpeg")
        {
            ArgumentList = { "-v", "error", "-y", "-i", source, "-t", "5", "-ac", "1", "-b:a", "64k", clip },
            RedirectStandardError = true
        };
        try
        {
            using System.Diagnostics.Process ffmpeg = System.Diagnostics.Process.Start(psi)!;
            string err = await ffmpeg.StandardError.ReadToEndAsync();
            await ffmpeg.WaitForExitAsync();
            if (ffmpeg.ExitCode != 0 || !File.Exists(clip))
            {
                throw new LiveTestFailure($"ffmpeg could not cut a soundboard clip from {source}: {err}");
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Check.Skip($"{source} is over Discord's soundboard limit (512 KB, 5.2 s) and ffmpeg is not installed");
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDelete(clip);
        return clip;
    }

    private static async Task<double?> DurationSecondsAsync(string file)
    {
        try
        {
            System.Diagnostics.ProcessStartInfo psi = new("ffprobe")
            {
                ArgumentList = { "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", file },
                RedirectStandardOutput = true
            };
            using System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi)!;
            string output = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            return double.TryParse(output.Trim(), System.Globalization.CultureInfo.InvariantCulture, out double d)
                ? d
                : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        uint crc = Crc(typeBytes, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        s.Write(crcBytes);
    }

    private static uint Crc(byte[] a, byte[] b)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte x in a)
        {
            c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8);
        }

        foreach (byte x in b)
        {
            c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8);
        }

        return c ^ 0xFFFFFFFF;
    }

    private static uint[] BuildCrcTable()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // best effort
        }
    }
}
