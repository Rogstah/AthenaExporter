using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse_Conversion;
using CUE4Parse_Conversion.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AthenaExporter;

internal abstract class CosmeticExporter(GameSession game, string codename)
{
    protected readonly GameSession game = game;
    protected readonly string codename = codename;
    protected readonly List<string> problems = new();
    protected string source;
    private readonly Dictionary<string, string> textureFiles = new(StringComparer.OrdinalIgnoreCase);

    public abstract Task RunAsync(string id);

    protected bool PrepareFolder()
    {
        source = Path.Combine(OutputFolder.Current, codename, "Source");
        if (Directory.Exists(source))
        {
            if (!Ui.Ask($"{codename} already exists. Replace its Source folder and settings? (y/n): ").Equals("y", StringComparison.OrdinalIgnoreCase))
                return false;
            Directory.Delete(source, true);
        }

        Directory.CreateDirectory(source);
        return true;
    }

    protected string MakeFolder(params string[] segments)
    {
        var path = Path.Combine(segments.Prepend(source).ToArray());
        Directory.CreateDirectory(path);
        return path;
    }

    protected UObject FindCosmetic(string id)
    {
        var path = game.FindAsset(id) ?? throw new Exception($"{id} was not found in the game files.");
        foreach (var version in game.Versions)
        {
            game.Provider.Versions.Game = version;
            var asset = Load(path);
            if (asset != null) return asset;
        }

        throw new Exception($"{id} could not be read. Mappings may be outdated.");
    }

    protected UObject Load(string path) => path == null ? null : game.Provider.SafeLoadPackageObject(path);

    protected static string First(JToken root, params string[] names) => names
        .SelectMany(name => Json.Find(root, name))
        .Select(Json.AssetPath)
        .FirstOrDefault(p => p != null);

    protected async Task SelectVersionAsync(string meshPath)
    {
        var temp = Directory.CreateTempSubdirectory("athena_probe_");
        try
        {
            foreach (var version in game.Versions.ToArray())
            {
                game.Provider.Versions.Game = version;
                try
                {
                    if (Load(meshPath) is USkeletalMesh mesh && mesh.SkeletalMaterials.Length > 0)
                    {
                        await ExportAsync(mesh, temp.FullName);
                        game.Prefer(version);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Ui.Warn($"{version}: {ex.Message}");
                }
            }
        }
        finally
        {
            temp.Delete(true);
        }

        throw new Exception("No supported engine version could read the mesh. Update CUE4Parse and the mappings.");
    }

    protected static async Task<List<string>> ExportAsync(UObject asset, string folder)
    {
        var options = new ExportOptions(
            meshFormat: EMeshFormat.ActorX,
            meshQuality: EMeshQuality.Highest,
            textureFormat: ETextureFormat.Png,
            exportMaterials: false);

        var session = new ExportSession();
        session.Add(asset);
        var results = await session.RunAsync(folder, options);
        var failed = results.FirstOrDefault(r => !r.Success);
        if (failed != null) throw new Exception(failed.Error?.Message ?? "Export failed");

        var files = results.SelectMany(r => r.DiskFilePaths ?? Array.Empty<string>()).ToList();
        if (files.Count == 0) throw new Exception("Nothing was exported");
        return files;
    }

    protected static async Task SaveFirstAsync(UObject asset, string destination, params string[] extensions)
    {
        var temp = Directory.CreateTempSubdirectory("athena_");
        try
        {
            var files = await ExportAsync(asset, temp.FullName);
            var file = files.Where(f => extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .OrderBy(f => f.Length).FirstOrDefault() ?? throw new Exception("Expected file was not produced");
            File.Copy(file, destination, true);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    protected async Task<bool> TryAsync(string label, Func<Task> action)
    {
        try
        {
            await action();
            Ui.Ok($"  {label}");
            return true;
        }
        catch (Exception ex)
        {
            problems.Add($"{label}: {ex.Message}");
            return false;
        }
    }

    protected async Task<string> SaveTextureAsync(UTexture2D texture)
    {
        var path = texture.GetPathName();
        if (textureFiles.TryGetValue(path, out var saved)) return saved;

        var name = texture.Name;
        for (var n = 2; textureFiles.ContainsValue(name); n++)
            name = texture.Name.Length > 2 && texture.Name[^2] == '_'
                ? $"{texture.Name[..^2]}_{n}{texture.Name[^2..]}"
                : $"{texture.Name}_{n}";

        if (!await TryAsync(name, () => SaveFirstAsync(texture, Path.Combine(source, "Textures", name + ".png"), ".png")))
            return null;
        textureFiles[path] = name;
        return name;
    }

    protected async Task AddMeshAsync(MeshSet meshes, string label, string folder, USkeletalMesh mesh, Dictionary<int, string> overrides)
    {
        var path = Path.Combine(folder, mesh.Name + ".psk");
        if (await TryAsync($"{label}: {mesh.Name}", () => SaveFirstAsync(mesh, path, ".psk", ".pskx")))
            meshes.Add(label, path, mesh, overrides, Load, problems);
    }

    protected static Dictionary<int, string> MaterialOverrides(JToken data)
    {
        var overrides = new Dictionary<int, string>();
        foreach (var item in Json.Find(data, "MaterialOverrides").OfType<JArray>().SelectMany(a => a))
        {
            var path = Json.AssetPath(item["OverrideMaterial"]);
            if (path != null) overrides[(int?)item["MaterialOverrideIndex"] ?? 0] = path;
        }

        return overrides;
    }

    protected Task<JArray> SaveMaterialsAsync(MeshSet meshes) => meshes.SaveAsync(Load, SaveTextureAsync,
        Path.Combine(source, "Textures"), Path.Combine(OutputFolder.Current, codename, "materials_report.txt"));

    protected void ReadStyleTextures(MeshSet meshes, List<JToken> styles)
    {
        var colorsOnly = false;
        foreach (var entry in styles.SelectMany(o => Json.Find(o, "VariantMaterialParams")).OfType<JArray>().SelectMany(a => a))
        {
            var material = Json.AssetPath(entry["MaterialToAlter"])?.Split('/', '.').Last();
            var textures = Json.Find(entry, "TextureParams").OfType<JArray>().SelectMany(a => a).ToList();
            colorsOnly |= new[] { "ColorParams", "FloatParams", "ScalarParams" }
                .Any(n => Json.Find(entry, n).OfType<JArray>().Any(a => a.Count > 0));
            if (material == null) continue;

            foreach (var item in textures)
            {
                var parameter = (string)(item["ParamName"] ?? item["ParameterName"]);
                var path = Json.AssetPath(item["Value"] ?? item["ParamValue"] ?? item["ParameterValue"]);
                if (parameter == null || path == null) continue;
                if (!meshes.StyleTextures.TryGetValue(material, out var list))
                    meshes.StyleTextures[material] = list = new List<(string, string)>();
                list.Add((parameter, path));
            }
        }

        if (colorsOnly)
            problems.Add("This style also changes material colors or values in game. UFMT materials cannot carry those over.");
    }

    protected static void ApplyMeshSwaps(List<JToken> styles, Func<string, bool> swap)
    {
        foreach (var entry in styles.SelectMany(o => Json.Find(o, "VariantMeshes")).OfType<JArray>().SelectMany(a => a))
        {
            var replacement = Json.AssetPath(entry["OverrideMesh"]);
            if (replacement != null) swap(replacement);
        }
    }

    protected async Task<(string Small, string Large)> ExportIconsAsync(string folder, string prefix, params JToken[] roots)
    {
        UTexture2D FindIcon(params string[] names) => roots
            .Select(r => Load(First(r, names)) as UTexture2D)
            .FirstOrDefault(t => t != null);

        var small = FindIcon("SmallPreviewImage", "Icon");
        var large = FindIcon("LargePreviewImage", "LargeIcon");
        small ??= large;
        large ??= small;
        if (small == null)
        {
            problems.Add("No icons found");
            return ("", "");
        }

        var smallName = IconName(small.Name, prefix, false);
        var largeName = IconName(large.Name, prefix, true);
        await TryAsync("Small icon", () => SaveFirstAsync(small, Path.Combine(source, folder, smallName + ".png"), ".png"));
        await TryAsync("Large icon", () => SaveFirstAsync(large, Path.Combine(source, folder, largeName + ".png"), ".png"));
        return (smallName, largeName);
    }

    private string IconName(string original, string prefix, bool large)
    {
        var normalized = original.Replace('_', '-');
        var matches = normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        var endsLarge = normalized.EndsWith("-L", StringComparison.OrdinalIgnoreCase);
        if (matches && endsLarge == large) return original;
        return $"{prefix}-{codename}" + (large ? "-L" : "");
    }

    protected JObject Details(JToken item)
    {
        string Text(string name) => Json.Find(item, name)
            .Select(t => (string)(t["LocalizedString"] ?? t["SourceString"]))
            .FirstOrDefault(s => !string.IsNullOrEmpty(s));

        var name = Text("ItemName") ?? codename;
        return new JObject
        {
            ["Name"] = name,
            ["Description"] = Text("ItemDescription") ?? name,
            ["Rarity"] = Json.Find(item, "Rarity").Select(t => (string)t).FirstOrDefault()?.Split("::").Last() ?? "Uncommon",
            ["Series"] = "None"
        };
    }

    protected async Task FinishAsync(JObject settings)
    {
        var folder = Path.Combine(OutputFolder.Current, codename);
        var file = Path.Combine(folder, codename + "_Settings.json");
        if (settings == null) File.Delete(file);
        else await File.WriteAllTextAsync(file, settings.ToString(Formatting.Indented));

        if (Styles.Report.Count > 0)
            await File.WriteAllTextAsync(Path.Combine(folder, "styles_report.json"), Styles.Report.ToString(Formatting.Indented));

        if (problems.Count == 0) Ui.Ok($"\nDone: {folder}");
        else
        {
            Ui.Warn($"\nFinished with {problems.Count} problem(s), check these before exporting:");
            foreach (var problem in problems) Ui.Warn("  " + problem);
        }
    }
}
