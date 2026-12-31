using Newtonsoft.Json.Linq;

namespace AthenaExporter;

internal static class Styles
{
    private static readonly string[] Visual = { "VariantParts", "VariantMaterials", "VariantMeshes", "VariantMaterialParams" };

    public static JArray Report { get; private set; } = new();

    public static List<JToken> Choose(JToken item)
    {
        Report = new JArray();
        var chosen = new List<JToken>();
        if (item is not JArray exports) return chosen;

        foreach (var reference in Json.Find(item, "ItemVariants").OfType<JArray>().SelectMany(a => a))
        {
            var objectPath = (string)reference["ObjectPath"];
            if (objectPath == null || !int.TryParse(objectPath[(objectPath.LastIndexOf('.') + 1)..], out var index)) continue;
            if (index >= exports.Count || exports[index]["Properties"] is not JObject properties) continue;

            Report.Add(exports[index].DeepClone());
            var channel = Label(properties["VariantChannelName"]) ?? (string)exports[index]["Type"] ?? "Style";
            if (!properties.Properties().Any(p => p.Name.EndsWith("Options") && p.Value is JArray))
                Ui.Warn($"\n{channel}: this kind of style is not supported yet");
            foreach (var property in properties.Properties().Where(p => p.Name.EndsWith("Options") && p.Value is JArray))
            {
                var options = ((JArray)property.Value).ToList();
                if (options.Count == 0) continue;
                var preset = Math.Max(0, options.FindIndex(o => (bool?)o["bIsDefault"] == true));

                if (!options.Any(ChangesModel))
                {
                    if (options.Count > 1)
                    {
                        Ui.Warn($"\n{channel}: not supported yet, the default look is exported");
                        for (var i = 0; i < options.Count; i++)
                            Ui.Info($"  - {Label(options[i]["VariantName"]) ?? $"Option {i + 1}"}");
                    }

                    continue;
                }

                chosen.Add(options.Count == 1 ? options[0] : Ask(channel, options, preset));
            }
        }

        return chosen;
    }

    private static bool ChangesModel(JToken option) =>
        Visual.Any(name => Json.Find(option, name).OfType<JArray>().Any(a => a.Count > 0));

    private static JToken Ask(string channel, List<JToken> options, int preset)
    {
        Ui.Info($"\n{channel}:");
        for (var i = 0; i < options.Count; i++)
            Ui.Info($"  {i + 1}. {Label(options[i]["VariantName"]) ?? $"Option {i + 1}"}{(i == preset ? "  (default)" : "")}");

        while (true)
        {
            var answer = Ui.Ask("Style number (Enter for default): ");
            if (answer.Length == 0) return options[preset];
            if (int.TryParse(answer, out var n) && n >= 1 && n <= options.Count) return options[n - 1];
            if (answer.Equals("exit", StringComparison.OrdinalIgnoreCase)) throw new Exception("Cancelled");
        }
    }

    private static string Label(JToken token) => token switch
    {
        null => null,
        JObject text => (string)(text["LocalizedString"] ?? text["SourceString"]),
        _ => token.ToString()
    };
}
