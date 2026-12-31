using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Objects.UObject;
using Newtonsoft.Json.Linq;

namespace AthenaExporter;

internal sealed class SkinExporter(GameSession session, string folderName) : CosmeticExporter(session, folderName)
{
    private sealed class Part
    {
        public string Type;
        public string Path;
        public string MeshPath;
        public JToken Data;
        public Dictionary<int, string> Overrides;
    }

    private static readonly string[] PartTypes = { "Body", "Head", "Faceacc", "Hat", "Charm" };
    private readonly List<JToken> documents = new();

    public override async Task RunAsync(string id)
    {
        var item = Parse(FindCosmetic(id));
        var parts = ReadParts(item);
        var styles = Styles.Choose(item);
        ApplyStyles(styles, parts);

        var body = parts.FirstOrDefault(p => p.Type == "Body");
        if (body == null || parts.All(p => p.Type != "Head"))
            throw new Exception("Could not find both a Body and a Head for this skin.");

        await SelectVersionAsync(body.MeshPath);
        if (!PrepareFolder()) return;

        foreach (var type in PartTypes) MakeFolder("Meshes", type);
        foreach (var type in new[] { "Body", "FaceAcc", "Hat" }) MakeFolder("Physics", type);
        MakeFolder("Textures");
        MakeFolder("Lobby_Animation");
        MakeFolder("Fbx", "Body");
        MakeFolder("Fbx", "Head");

        var meshes = new MeshSet();
        foreach (var part in parts.OrderBy(p => Array.IndexOf(PartTypes, p.Type)))
            await ExportPartAsync(part, meshes);

        ReadStyleTextures(meshes, styles);
        meshes.AskAboutHair();
        var materials = await SaveMaterialsAsync(meshes);
        var icons = await ExportIconsAsync("Textures", "T-Soldier", documents.ToArray());
        await TryAsync("Lobby animation", ExportAnimationAsync);

        var settings = Details(item);
        settings["Gender"] = Gender(body);
        settings["SmallIcon"] = icons.Small;
        settings["LargeIcon"] = icons.Large;
        settings["CID"] = "CID_" + codename;
        settings["Materials"] = materials;
        await FinishAsync(settings);
    }

    private JToken Parse(UObject asset)
    {
        var token = Json.Parse(asset);
        documents.Add(token);
        return token;
    }

    private static string Gender(Part body)
    {
        var permitted = Json.Find(body.Data, "GenderPermitted").Select(t => t.ToString()).FirstOrDefault();
        if (permitted?.EndsWith("Female") == true) return "Female";
        if (permitted?.EndsWith("Male") == true) return "Male";
        return body.MeshPath.Contains("/Female/", StringComparison.OrdinalIgnoreCase) ? "Female" : "Male";
    }

    private Part ReadPart(string path)
    {
        var asset = Load(path);
        if (asset == null)
        {
            problems.Add($"Character part could not be loaded: {path}");
            return null;
        }

        var data = Parse(asset);
        foreach (var extra in Json.Find(data, "AdditionalData").SelectMany(Json.AssetPaths).ToList())
        {
            var additional = Load(extra);
            if (additional != null) Parse(additional);
        }

        var raw = Json.Find(data, "CharacterPartType").Select(t => (string)t).FirstOrDefault()?.Split("::").Last() ?? "Head";
        var type = raw switch
        {
            "Body" => "Body",
            "Head" => "Head",
            "Face" => "Faceacc",
            "Hat" => "Hat",
            "Charm" or "MiscOrTail" => "Charm",
            _ => null
        };

        var mesh = First(data, "SkeletalMesh");
        if (type == null || mesh == null) return null;
        return new Part { Type = type, Path = path, MeshPath = mesh, Data = data, Overrides = MaterialOverrides(data) };
    }

    private List<Part> ReadParts(JToken item)
    {
        var paths = Json.Find(item, "BaseCharacterParts").SelectMany(Json.AssetPaths).ToList();
        if (paths.Count == 0)
        {
            var hero = Load(First(item, "HeroDefinition"));
            if (hero != null)
            {
                foreach (var path in Json.Find(Parse(hero), "Specializations").SelectMany(Json.AssetPaths).ToList())
                {
                    var specialization = Load(path);
                    if (specialization != null)
                        paths.AddRange(Json.Find(Parse(specialization), "CharacterParts").SelectMany(Json.AssetPaths));
                }
            }
        }

        var parts = new List<Part>();
        foreach (var path in paths.Distinct())
        {
            var part = ReadPart(path);
            if (part != null && parts.All(p => p.Type != part.Type)) parts.Add(part);
        }

        return parts;
    }

    private static string Leaf(string path) => path?.Split('/', '.').Last() ?? "";

    private void ApplyStyles(List<JToken> options, List<Part> parts)
    {
        foreach (var path in options.SelectMany(o => Json.Find(o, "VariantParts")).SelectMany(Json.AssetPaths))
        {
            var part = ReadPart(path);
            if (part == null) continue;
            parts.RemoveAll(p => p.Type == part.Type);
            parts.Add(part);
        }

        foreach (var entry in options.SelectMany(o => Json.Find(o, "VariantMeshes")).OfType<JArray>().SelectMany(a => a))
        {
            var from = Leaf(Json.AssetPath(entry["MeshToSwap"]));
            var to = Json.AssetPath(entry["OverrideMesh"]);
            if (to == null) continue;
            var target = parts.FirstOrDefault(p => Leaf(p.MeshPath).Equals(from, StringComparison.OrdinalIgnoreCase));
            if (target != null) target.MeshPath = to;
            else problems.Add($"Style mesh could not be placed: {Leaf(to)}");
        }

        foreach (var entry in options.SelectMany(o => Json.Find(o, "VariantMaterials")).OfType<JArray>().SelectMany(a => a))
        {
            var material = Json.AssetPath(entry["OverrideMaterial"]);
            if (material == null) continue;
            var component = Leaf(Json.AssetPath(entry["ComponentToOverride"]));
            var target = parts.FirstOrDefault(p => component.Length > 0 &&
                (Leaf(p.Path).Equals(component, StringComparison.OrdinalIgnoreCase) ||
                 Leaf(p.MeshPath).Equals(component, StringComparison.OrdinalIgnoreCase)));

            var index = (int?)entry["MaterialOverrideIndex"] ?? 0;
            var swap = Leaf(Json.AssetPath(entry["MaterialToSwap"]));
            if (target == null && swap.Length > 0)
            {
                foreach (var candidate in parts)
                {
                    if (Load(candidate.MeshPath) is not USkeletalMesh mesh) continue;
                    var found = Array.FindIndex(mesh.SkeletalMaterials, m =>
                        m.MaterialInterface != null && m.MaterialInterface.TryLoad(out var o) && o.Name == swap);
                    if (found < 0) continue;
                    target = candidate;
                    index = found;
                    break;
                }
            }

            if (target != null) target.Overrides[index] = material;
            else problems.Add($"Style material could not be placed: {Leaf(material)}");
        }
    }

    private async Task ExportPartAsync(Part part, MeshSet meshes)
    {
        if (Load(part.MeshPath) is not USkeletalMesh mesh)
        {
            problems.Add($"{part.Type}: mesh could not be loaded");
            return;
        }

        await AddMeshAsync(meshes, part.Type, Path.Combine(source, "Meshes", part.Type), mesh, part.Overrides);

        if (part.Type is "Head" or "Charm") return;
        if (mesh.GetOrDefault<FPackageIndex>("PhysicsAsset") is { } index && index.TryLoad(out var physics))
        {
            var folder = part.Type == "Faceacc" ? "FaceAcc" : part.Type;
            await TryAsync($"{part.Type} physics: {physics.Name}", () =>
                File.WriteAllTextAsync(Path.Combine(source, "Physics", folder, physics.Name + ".json"), Json.Package(physics)));
        }
    }

    private async Task ExportAnimationAsync()
    {
        var path = documents
            .Select(d => First(d, "FrontendAnimMontageIdleOverride", "FrontEndAnimMontageIdleOverride"))
            .FirstOrDefault(p => p != null);
        if (path == null)
        {
            var name = Ui.Ask("No lobby animation is linked to this skin. Animation asset name (Enter to skip): ");
            if (name.Length == 0)
            {
                Ui.Info("  Lobby animation skipped");
                return;
            }

            path = game.FindAsset(name) ?? throw new Exception($"{name} was not found");
        }

        var asset = Load(path) ?? throw new Exception("Animation could not be loaded");
        if (asset.ExportType == "AnimMontage")
            asset = Load(First(Json.Parse(asset), "AnimReference")) ?? throw new Exception("The montage has no readable animation");

        var folder = Path.Combine(source, "Lobby_Animation");
        await SaveFirstAsync(asset, Path.Combine(folder, asset.Name + ".psa"), ".psa");
        await File.WriteAllTextAsync(Path.Combine(folder, asset.Name + ".json"), Json.Package(asset));
    }
}
