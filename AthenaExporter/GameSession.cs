using CUE4Parse.Compression;
using CUE4Parse.FileProvider;
using CUE4Parse.MappingsProvider.Usmap;
using CUE4Parse.UE4.IO;
using CUE4Parse.UE4.Versions;

namespace AthenaExporter;

internal sealed class GameSession
{
    public DefaultFileProvider Provider { get; private init; }
    public List<EGame> Versions { get; private init; }

    public string FindAsset(string name)
    {
        var suffix = "/" + name + ".uasset";
        var key = Provider.Files.Keys
            .Where(k => k.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(k => k.Contains("Cosmetics", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
        return key?[..^".uasset".Length];
    }

    public void Prefer(EGame version)
    {
        Versions.Remove(version);
        Versions.Insert(0, version);
    }

    public static async Task<GameSession> OpenAsync()
    {
        var paks = GameLocator.FindPaks();
        Ui.Ok($"Paks: {paks}");

        await OodleHelper.InitializeAsync(Path.Combine(AppContext.BaseDirectory, OodleHelper.OODLE_NAME_CURRENT));
        if (OodleHelper.Instance == null) throw new Exception("Oodle could not be downloaded. Check your internet connection.");
        await ZlibHelper.InitializeAsync();

        var versions = GameLocator.VersionCandidates(paks);
        var provider = new DefaultFileProvider(paks, SearchOption.TopDirectoryOnly,
            new VersionContainer(versions[0], optionOverrides: new Dictionary<string, bool>
            {
                ["SkeletalMesh.KeepMobileMinLODSettingOnDesktop"] = true
            }), StringComparer.OrdinalIgnoreCase);
        provider.MappingsContainer = new FileUsmapTypeMappingsProvider(await Remote.MappingsAsync());

        var chunks = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "cache", "chunks"));
        provider.OnDemandOptions = new IoStoreOnDemandOptions
        {
            ChunkHostUri = new Uri("https://egdownload.fastly-edge.com/"),
            ChunkCacheDirectory = chunks,
            Timeout = TimeSpan.FromSeconds(90)
        };

        Ui.Info("Mounting game files, this can take a few minutes the first time...");
        provider.Initialize();
        var mounted = provider.SubmitKeys(await Remote.KeysAsync());
        provider.PostMount();
        await MountCloudAsync(provider, paks);
        provider.LoadVirtualPaths();

        if (provider.Files.Count == 0)
            throw new Exception("No files could be opened. The AES keys probably do not match your Fortnite version yet.");

        Ui.Ok($"Ready: {mounted} archives, {provider.Files.Count} files");
        return new GameSession { Provider = provider, Versions = versions };
    }

    private static async Task MountCloudAsync(DefaultFileProvider provider, string paks)
    {
        try
        {
            var ini = Path.GetFullPath(Path.Combine(paks, "..", "..", "..", "Cloud", "IoStoreOnDemand.ini"));
            if (!File.Exists(ini)) return;
            var line = File.ReadAllLines(ini).FirstOrDefault(l => l.Contains("TocPath"));
            var name = line?.Split('"').Reverse().Skip(1).FirstOrDefault()?.Split('/').Last();
            if (name == null) return;
            var toc = Path.Combine(Path.GetDirectoryName(ini), name);
            if (!File.Exists(toc)) return;
            provider.RegisterVfs(new IoChunkToc(toc, provider.Versions));
            await provider.MountAsync();
        }
        catch (Exception ex)
        {
            Ui.Warn($"Streamed assets are unavailable: {ex.Message}");
        }
    }
}
