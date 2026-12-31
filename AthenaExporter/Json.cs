using CUE4Parse.UE4.Assets.Exports;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AthenaExporter;

internal static class Json
{
    public static string Package(UObject asset) =>
        JsonConvert.SerializeObject(asset.Owner.GetExports().ToArray(), Formatting.Indented);

    public static JToken Parse(UObject asset) => JToken.Parse(Package(asset));

    public static IEnumerable<JToken> Find(JToken root, string name)
    {
        if (root is not JContainer container) return Enumerable.Empty<JToken>();
        return container.DescendantsAndSelf().OfType<JProperty>()
            .Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Value);
    }

    public static string AssetPath(JToken token)
    {
        if (token == null) return null;
        if (token.Type == JTokenType.String) return Clean((string)token);
        if (token is not JObject obj) return null;

        var soft = (string)obj["AssetPathName"];
        if (soft != null) return Clean(soft);

        var hard = (string)obj["ObjectPath"];
        if (hard == null) return null;
        var dot = hard.LastIndexOf('.');
        return Clean(dot > 0 ? hard[..dot] : hard);
    }

    public static IEnumerable<string> AssetPaths(JToken token)
    {
        var items = token is JArray array ? array.AsEnumerable() : new[] { token };
        return items.Select(AssetPath).Where(p => p != null);
    }

    private static string Clean(string path) => string.IsNullOrEmpty(path) || path == "None" ? null : path;
}
