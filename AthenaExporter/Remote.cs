using System.IO.Compression;
using CUE4Parse.Encryption.Aes;
using CUE4Parse.UE4.Objects.Core.Misc;
using Newtonsoft.Json.Linq;

namespace AthenaExporter;

internal static class Remote
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly string Cache = Path.Combine(AppContext.BaseDirectory, "cache");

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AthenaExporter/1.0");
        return client;
    }

    public static async Task<Dictionary<FGuid, FAesKey>> KeysAsync()
    {
        Directory.CreateDirectory(Cache);
        var file = Path.Combine(Cache, "aes.json");
        foreach (var url in new[] { "https://uedb.dev/svc/api/v1/fortnite/aes", "https://fortnite-api.com/v2/aes" })
        {
            try
            {
                var text = await Http.GetStringAsync(url);
                var keys = ParseKeys(text);
                if (keys.Count == 0) continue;
                await File.WriteAllTextAsync(file, text);
                return keys;
            }
            catch (Exception ex)
            {
                Ui.Warn($"Keys from {url} failed: {ex.Message}");
            }
        }

        if (File.Exists(file)) return ParseKeys(await File.ReadAllTextAsync(file));
        throw new Exception("No AES keys available. Check your internet connection.");
    }

    private static Dictionary<FGuid, FAesKey> ParseKeys(string text)
    {
        var root = JObject.Parse(text);
        var data = root["data"] as JObject ?? root;
        var keys = new Dictionary<FGuid, FAesKey>();
        var main = (string)data["mainKey"];
        if (!string.IsNullOrEmpty(main)) keys[new FGuid()] = new FAesKey(Hex(main));
        foreach (var item in data["dynamicKeys"] as JArray ?? new JArray())
        {
            var guid = (string)(item["guid"] ?? item["pakGuid"]);
            var key = (string)item["key"];
            if (!string.IsNullOrEmpty(guid) && !string.IsNullOrEmpty(key)) keys[new FGuid(guid)] = new FAesKey(Hex(key));
        }

        return keys;
    }

    private static string Hex(string key) => key.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? key : "0x" + key;

    public static async Task<string> MappingsAsync()
    {
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "Mappings"));
        var manual = folder.GetFiles("manual*.usmap").FirstOrDefault();
        if (manual != null) return manual.FullName;

        try
        {
            var root = JObject.Parse(await Http.GetStringAsync("https://uedb.dev/svc/api/v1/fortnite/mappings"));
            var url = (string)root["mappings"]?["ZStandard"] ?? throw new Exception("Unexpected response");
            var target = Path.Combine(folder.FullName, Path.GetFileName(Uri.UnescapeDataString(new Uri(url).AbsolutePath)));
            if (!File.Exists(target) || new FileInfo(target).Length == 0)
                await File.WriteAllBytesAsync(target, await Http.GetByteArrayAsync(url));
            return target;
        }
        catch (Exception ex)
        {
            Ui.Warn($"Mappings download failed: {ex.Message}");
        }

        var latest = folder.GetFiles("*.usmap").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
        return latest?.FullName ?? throw new Exception("No mappings. Put a file named manual.usmap in the Mappings folder.");
    }

    public static async Task<string> VgmStreamAsync()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "tools", "vgmstream");
        var exe = Path.Combine(folder, "vgmstream-cli.exe");
        if (File.Exists(exe)) return exe;

        Ui.Info("Downloading vgmstream audio decoder...");
        var zip = await Http.GetByteArrayAsync("https://github.com/vgmstream/vgmstream/releases/latest/download/vgmstream-win64.zip");
        Directory.CreateDirectory(folder);
        using var archive = new ZipArchive(new MemoryStream(zip));
        archive.ExtractToDirectory(folder, true);
        return File.Exists(exe) ? exe : throw new Exception("vgmstream-cli.exe was not found in the download");
    }
}
