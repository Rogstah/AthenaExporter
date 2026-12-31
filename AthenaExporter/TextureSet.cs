using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.Texture;
using Newtonsoft.Json.Linq;

namespace AthenaExporter;

internal enum Channel
{
    Diffuse,
    Mask,
    Normal,
    Specular
}

internal static class TextureFinder
{
    private static readonly Dictionary<Channel, string[]> Parameters = new()
    {
        [Channel.Diffuse] = new[] { "diffuse", "diffusetexture", "diffusemap", "basecolor", "basecolortexture", "albedo" },
        [Channel.Mask] = new[] { "m", "mask", "masktexture", "maskmap" },
        [Channel.Normal] = new[] { "normals", "normal", "normalmap", "normaltexture" },
        [Channel.Specular] = new[] { "specularmasks", "specularmask", "specular", "srm", "speculartexture" }
    };

    private static readonly Dictionary<Channel, string[]> Suffixes = new()
    {
        [Channel.Diffuse] = new[] { "_D", "_Diffuse", "_BC", "_BaseColor", "_Albedo" },
        [Channel.Mask] = new[] { "_M", "_Mask" },
        [Channel.Normal] = new[] { "_N", "_Normal", "_Normals" },
        [Channel.Specular] = new[] { "_S", "_SRM", "_SpecularMasks" }
    };

    private static readonly string[] DiffuseWords = { "diffuse", "basecolor", "albedo" };

    private static readonly string[] Placeholders = { "simplewhite", "simpleblack", "default", "black", "white", "flat", "blank", "placeholder", "noise" };

    public sealed class Result
    {
        public Dictionary<Channel, UTexture2D> Selected;
        public List<(string Parameter, UTexture2D Texture)> All = new();
        public List<(string Parameter, float R, float G, float B)> Colors = new();
    }

    public static Result Find(UObject material, Func<string, UObject> load, List<(string Parameter, string Path)> styleTextures)
    {
        var found = new Result();
        var candidates = found.All;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (parameter, path) in styleTextures)
            if (used.Add(parameter) && load(path) is UTexture2D styled)
                candidates.Add((parameter, styled));
        var current = material;

        for (var depth = 0; current != null && depth < 8; depth++)
        {
            var data = Json.Parse(current);
            foreach (var item in Json.Find(data, "TextureParameterValues").OfType<JArray>().SelectMany(a => a))
            {
                var parameter = (string)(item["ParameterInfo"]?["Name"] ?? item["ParameterName"]) ?? "";
                if (!used.Add(parameter)) continue;
                if (load(Json.AssetPath(item["ParameterValue"])) is UTexture2D texture && !IsPlaceholder(texture))
                    candidates.Add((parameter, texture));
            }

            foreach (var item in Json.Find(data, "VectorParameterValues").OfType<JArray>().SelectMany(a => a))
            {
                var parameter = (string)(item["ParameterInfo"]?["Name"] ?? item["ParameterName"]) ?? "";
                if (item["ParameterValue"] is JObject color && found.Colors.All(c => c.Parameter != parameter))
                    found.Colors.Add((parameter, (float?)color["R"] ?? 0, (float?)color["G"] ?? 0, (float?)color["B"] ?? 0));
            }

            current = load(Json.Find(data, "Parent").Select(Json.AssetPath).FirstOrDefault(p => p != null));
        }

        var result = found.Selected = Pick(candidates);
        if (result.ContainsKey(Channel.Diffuse) || material is not UMaterialInterface surface) return found;

        try
        {
            var parameters = new CMaterialParams2();
            surface.GetParams(parameters, EMaterialDepth.AllLayers);
            var fallback = new List<(string, UTexture2D)>();
            foreach (var pair in parameters.Textures)
                if (pair.Value.TryLoad<UTexture2D>(out var texture) && !IsPlaceholder(texture))
                    fallback.Add((pair.Key, texture));
            found.All.AddRange(fallback);
            foreach (var pair in Pick(fallback)) result.TryAdd(pair.Key, pair.Value);
        }
        catch (Exception)
        {
            return found;
        }

        return found;
    }

    private static Dictionary<Channel, UTexture2D> Pick(List<(string Parameter, UTexture2D Texture)> candidates)
    {
        var result = new Dictionary<Channel, UTexture2D>();
        foreach (var channel in Enum.GetValues<Channel>())
        {
            var texture = Parameters[channel]
                .Select(name => candidates.FirstOrDefault(c => Normalize(c.Parameter) == name).Texture)
                .FirstOrDefault(t => t != null);
            texture ??= candidates.FirstOrDefault(c => Suffixes[channel].Any(s => c.Texture.Name.EndsWith(s, StringComparison.OrdinalIgnoreCase))).Texture;
            if (channel == Channel.Diffuse)
                texture ??= candidates.FirstOrDefault(c => DiffuseWords.Any(w => Normalize(c.Parameter).Contains(w))).Texture;
            if (texture != null) result[channel] = texture;
        }

        return result;
    }

    private static string Normalize(string name) => name.Replace(" ", "").Replace("_", "").ToLowerInvariant();

    private static bool IsPlaceholder(UTexture2D texture) =>
        texture.GetPathName().StartsWith("Engine/", StringComparison.OrdinalIgnoreCase) ||
        Placeholders.Any(p => texture.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase) ||
                              texture.Name.StartsWith("T_" + p, StringComparison.OrdinalIgnoreCase));
}
