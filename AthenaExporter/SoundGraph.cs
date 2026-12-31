using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Sound;
using Newtonsoft.Json.Linq;
using Serilog.Events;

namespace AthenaExporter;

internal static class SoundGraph
{
    private static readonly string[] Types = { "SoundWave", "SoundCue", "MetaSoundSource", "MetaSoundPatch" };

    public sealed record Found(USoundWave Wave, string Context);

    private static IEnumerable<(string Path, string Context)> References(JToken root)
    {
        if (root is not JContainer container) yield break;

        foreach (var obj in container.DescendantsAndSelf().OfType<JObject>())
        {
            var type = ((string)obj["ObjectName"])?.Split('\'')[0];
            var soft = obj["AssetPathName"] != null && obj.Path.Contains("Sound", StringComparison.OrdinalIgnoreCase);
            if (!soft && (type == null || !Types.Contains(type))) continue;
            var path = Json.AssetPath(obj);
            if (path != null) yield return (path, obj.Path);
        }
    }

    public static List<Found> Walk(IEnumerable<JToken> roots, Func<string, UObject> load)
    {
        var found = new Dictionary<string, Found>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string Path, string Context)>(roots.SelectMany(References));

        while (queue.Count > 0 && visited.Count < 400)
        {
            var (path, context) = queue.Dequeue();
            if (!visited.Add(path)) continue;
            var asset = load(path);
            if (asset == null) continue;
            if (asset is USoundWave wave && wave.ExportType == "SoundWave")
                found.TryAdd(wave.GetPathName(), new Found(wave, context));
            else if (Types.Contains(asset.ExportType))
                foreach (var next in References(Json.Parse(asset)))
                    queue.Enqueue((next.Path, context + " " + next.Context));
        }

        return found.Values.ToList();
    }

    public static List<Found> Search(GameSession game, string token, Func<string, UObject> load)
    {
        if (token.Length < 3) return new List<Found>();

        var previous = Program.LogLevel.MinimumLevel;
        Program.LogLevel.MinimumLevel = LogEventLevel.Fatal;
        try
        {
            return game.Provider.Files.Keys
                .Where(k => k.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase) &&
                            k.Split('/').Last().Contains(token, StringComparison.OrdinalIgnoreCase))
                .Take(300)
                .Select(k => load(k[..^".uasset".Length]))
                .OfType<USoundWave>()
                .Where(w => w.ExportType == "SoundWave")
                .Select(w => new Found(w, ""))
                .ToList();
        }
        finally
        {
            Program.LogLevel.MinimumLevel = previous;
        }
    }
}
