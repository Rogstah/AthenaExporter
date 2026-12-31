using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Objects.UObject;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AthenaExporter;

internal sealed class PickaxeExporter(GameSession session, string folderName) : CosmeticExporter(session, folderName)
{
    private static readonly (string Folder, string[] Words)[] Categories =
    {
        ("Impact", new[] { "impact", "hit" }),
        ("Swing", new[] { "swing", "whoosh", "swipe", "firesound", "primaryfire" }),
        ("Ready", new[] { "ready", "equip", "reload", "pickup", "draw", "deploy", "select" })
    };

    public override async Task RunAsync(string id)
    {
        var item = Json.Parse(FindCosmetic(id));
        var weapon = Load(First(item, "WeaponDefinition")) ?? throw new Exception("This item has no weapon definition. Is it a PID?");
        var weaponData = Json.Parse(weapon);
        var documents = new List<JToken> { item, weaponData };

        var actor = LoadExports(First(weaponData, "WeaponActorClass"));
        if (actor != null) documents.Add(actor);

        var meshPath = First(weaponData, "WeaponMeshOverride")
                       ?? (actor == null ? null : First(actor, "SkeletalMesh", "SkinnedAsset", "SkeletalMeshAsset", "WeaponMeshOverride"));
        if (meshPath == null)
            throw new Exception("No skeletal mesh was found for this pickaxe. UFMT cannot use static-mesh pickaxes.");

        var styles = Styles.Choose(item);
        ApplyMeshSwaps(styles, replacement =>
        {
            meshPath = replacement;
            return true;
        });

        await SelectVersionAsync(meshPath);
        var mesh = Load(meshPath) as USkeletalMesh ?? throw new Exception("The pickaxe mesh could not be loaded.");
        if (!PrepareFolder()) return;

        MakeFolder("Meshes");
        MakeFolder("Physics");
        MakeFolder("Textures");
        foreach (var category in Categories) MakeFolder("Sounds", category.Folder);

        var meshes = new MeshSet();
        var overrides = MaterialOverrides(weaponData);
        foreach (var pair in MaterialOverrides(item)) overrides[pair.Key] = pair.Value;
        foreach (var entry in styles.SelectMany(o => Json.Find(o, "VariantMaterials")).OfType<JArray>().SelectMany(a => a))
        {
            var path = Json.AssetPath(entry["OverrideMaterial"]);
            if (path != null) overrides[(int?)entry["MaterialOverrideIndex"] ?? 0] = path;
        }

        ReadStyleTextures(meshes, styles);
        await AddMeshAsync(meshes, "Pickaxe", Path.Combine(source, "Meshes"), mesh, overrides);
        var materials = await SaveMaterialsAsync(meshes);

        if (mesh.GetOrDefault<FPackageIndex>("PhysicsAsset") is { } index && index.TryLoad(out var physics))
            await TryAsync($"Physics: {physics.Name}", () =>
                File.WriteAllTextAsync(Path.Combine(source, "Physics", physics.Name + ".json"), Json.Package(physics)));

        await ExportIconsAsync("Textures", "T-Icon", item, weaponData);
        await ExportSoundsAsync(id, documents);

        if (First(weaponData, "WeaponMeshOffhandOverride") != null)
            problems.Add("This is a dual pickaxe. UFMT supports one mesh, so only the main hand was exported.");

        var settings = Details(item);
        settings["PID"] = "Pickaxe_ID_" + codename;
        settings["Materials"] = materials;
        await FinishAsync(settings);
    }

    private JToken LoadExports(string path)
    {
        if (path == null) return null;
        var slash = path.LastIndexOf('/');
        var dot = path.IndexOf('.', slash + 1);
        var package = dot > 0 ? path[..dot] : path;
        return game.Provider.TryLoadPackage(package, out var loaded)
            ? JToken.Parse(JsonConvert.SerializeObject(loaded.GetExports().ToArray()))
            : null;
    }

    private static string Classify(SoundGraph.Found found)
    {
        foreach (var text in new[] { found.Wave.Name, found.Context })
        foreach (var category in Categories)
            if (category.Words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase)))
                return category.Folder;
        return null;
    }

    private async Task ExportSoundsAsync(string id, List<JToken> documents)
    {
        var found = SoundGraph.Walk(documents, Load);
        if (found.Count == 0) found = SoundGraph.Search(game, id.Split('_').Last(), Load);
        var sorted = Categories.ToDictionary(c => c.Folder, c => found.Where(f => Classify(f) == c.Folder).Take(8).ToList());

        foreach (var category in new[] { "Swing", "Impact" })
        {
            if (sorted[category].Count > 0) continue;
            Ui.Warn($"\nNo {category} sound could be identified.");
            for (var i = 0; i < found.Count; i++) Ui.Info($"  {i + 1}. {found[i].Wave.Name}");
            var answer = Ui.Ask(found.Count > 0
                ? $"{category}: numbers or SoundWave names, separated by commas (Enter to skip): "
                : $"{category}: SoundWave names, separated by commas (Enter to skip): ");
            foreach (var value in answer.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (int.TryParse(value, out var n) && n >= 1 && n <= found.Count) sorted[category].Add(found[n - 1]);
                else if (Load(game.FindAsset(value)) is CUE4Parse.UE4.Assets.Exports.Sound.USoundWave wave)
                    sorted[category].Add(new SoundGraph.Found(wave, ""));
                else problems.Add($"Sound not found: {value}");
            }

            if (sorted[category].Count == 0)
                problems.Add($"UFMT requires at least one .wav in Sounds\\{category}. Add one before exporting.");
        }

        foreach (var pair in sorted)
            foreach (var sound in pair.Value)
                await TryAsync($"{pair.Key}: {sound.Wave.Name}", () =>
                    Audio.SaveWavAsync(sound.Wave, Path.Combine(source, "Sounds", pair.Key, sound.Wave.Name + ".wav")));
    }
}
