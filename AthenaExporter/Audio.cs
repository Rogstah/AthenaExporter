using System.Diagnostics;
using CUE4Parse_Conversion.Sounds;
using CUE4Parse.UE4.Assets.Exports.Sound;

namespace AthenaExporter;

internal static class Audio
{
    public static async Task SaveWavAsync(USoundWave wave, string destination)
    {
        wave.Decode(true, out var format, out var data);
        if (data == null || data.Length == 0) throw new Exception("The sound has no readable audio data");

        var temp = Directory.CreateTempSubdirectory("athena_audio_");
        try
        {
            var input = Path.Combine(temp.FullName, "input." + format.ToLowerInvariant());
            var output = Path.Combine(temp.FullName, "output.wav");
            await File.WriteAllBytesAsync(input, data);

            if (format.Equals("WAV", StringComparison.OrdinalIgnoreCase)) output = input;
            else if (format.Equals("RADA", StringComparison.OrdinalIgnoreCase))
            {
                var decoder = Path.Combine(AppContext.BaseDirectory, "tools", "radadec.exe");
                if (!File.Exists(decoder))
                    throw new Exception($"This sound uses RAD Audio. Put radadec.exe (same one FModel uses) at {decoder}");
                await RunAsync(decoder, "-i", input, "-o", output);
            }
            else await RunAsync(await Remote.VgmStreamAsync(), "-i", "-o", output, input);

            WriteCanonical(await File.ReadAllBytesAsync(output), destination);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private static async Task RunAsync(string exe, params string[] arguments)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);

        using var process = Process.Start(info) ?? throw new Exception($"Could not start {Path.GetFileName(exe)}");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        await output;
        if (process.ExitCode != 0) throw new Exception($"{Path.GetFileName(exe)} failed: {(await error).Trim()}");
    }

    private static void WriteCanonical(byte[] wav, string destination)
    {
        short channels = 0, bits = 0, encoding = 0;
        var rate = 0;
        var offset = 12;

        while (offset + 8 <= wav.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(wav, offset, 4);
            var size = BitConverter.ToInt32(wav, offset + 4);
            var body = offset + 8;
            if (id == "fmt ")
            {
                encoding = BitConverter.ToInt16(wav, body);
                channels = BitConverter.ToInt16(wav, body + 2);
                rate = BitConverter.ToInt32(wav, body + 4);
                bits = BitConverter.ToInt16(wav, body + 14);
            }
            else if (id == "data")
            {
                if (channels == 0 || bits != 16 || encoding is not (1 or -2))
                    throw new Exception("Only 16-bit PCM audio is supported");
                size = Math.Min(size, wav.Length - body);
                using var writer = new BinaryWriter(File.Create(destination));
                writer.Write("RIFF"u8);
                writer.Write(36 + size);
                writer.Write("WAVEfmt "u8);
                writer.Write(16);
                writer.Write((short)1);
                writer.Write(channels);
                writer.Write(rate);
                writer.Write(rate * channels * 2);
                writer.Write((short)(channels * 2));
                writer.Write(bits);
                writer.Write("data"u8);
                writer.Write(size);
                writer.Write(wav, body, size);
                return;
            }

            offset = body + size + (size & 1);
        }

        throw new Exception("The decoder did not produce a valid WAV file");
    }
}
