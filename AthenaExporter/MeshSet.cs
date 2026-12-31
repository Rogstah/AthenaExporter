using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.Texture;
using Newtonsoft.Json.Linq;

namespace AthenaExporter;

internal sealed class MeshSet
{
    public sealed class Slot
    {
        public int Index;
        public string Name;
        public UObject Material;
        public bool Removed;
    }

    public sealed class Entry
    {
        public string Label;
        public string Path;
        public Psk Psk;
        public List<Slot> Slots = new();
    }

    private static readonly Regex Invisible = new("invisible|(^|_)invis(_|$)|(^|_)hidden(_|$)|nodraw|fullytransparent", RegexOptions.IgnoreCase);

    public List<Entry> Entries { get; } = new();
    public Dictionary<string, List<(string Parameter, string Path)>> StyleTextures { get; } = new(StringComparer.OrdinalIgnoreCase);
    private readonly StringBuilder report = new();

    public void Add(string label, string path, USkeletalMesh mesh, Dictionary<int, string> overrides, Func<string, UObject> load, List<string> problems)
    {
        var entry = new Entry { Label = label, Path = path, Psk = Psk.Load(path) };
        var originals = new List<UObject>();
        foreach (var slot in mesh.SkeletalMaterials)
        {
            UObject material = null;
            slot.MaterialInterface?.TryLoad(out material);
            originals.Add(material);
        }

        var names = entry.Psk.MaterialNames();
        for (var i = 0; i < names.Count; i++)
        {
            var index = originals.FindIndex(m => m != null && m.Name.Equals(names[i], StringComparison.OrdinalIgnoreCase));
            var material = index >= 0 ? originals[index] : null;
            if (index >= 0 && overrides.TryGetValue(index, out var replacement))
            {
                var loaded = load(replacement);
                if (loaded != null) material = loaded;
                else problems.Add($"{label}: override material could not be loaded: {replacement}");
            }

            if (material == null) problems.Add($"{label}: material {names[i]} could not be loaded");
            entry.Slots.Add(new Slot { Index = i, Name = names[i], Material = material });
        }

        Remove(entry, entry.Slots.Where(s => s.Material != null && Invisible.IsMatch(s.Material.Name)).ToList());
        Entries.Add(entry);
    }

    private static void Remove(Entry entry, List<Slot> slots)
    {
        if (slots.Count == 0) return;
        if (!entry.Psk.RemoveFaces(slots.Select(s => s.Index).ToHashSet())) return;
        foreach (var slot in slots)
        {
            slot.Removed = true;
            Ui.Info($"  Removed hidden section {slot.Name} from {entry.Label}");
        }
    }

    public void AskAboutHair()
    {
        var hair = Entries
            .SelectMany(e => e.Slots.Where(s => !s.Removed &&
                    (s.Name.Contains("hair", StringComparison.OrdinalIgnoreCase) ||
                     s.Material?.Name.Contains("hair", StringComparison.OrdinalIgnoreCase) == true))
                .Select(s => (Entry: e, Slot: s)))
            .ToList();
        var parts = hair.Select(h => h.Entry.Label).Distinct().ToList();
        var hatOverHead = parts.Contains("Head") && Entries.Any(e => e.Label == "Hat");
        if (parts.Count < 2 && !hatOverHead) return;

        Ui.Warn("\nThis skin may show two hairstyles. Hair sections:");
        for (var i = 0; i < hair.Count; i++) Ui.Info($"  {i + 1}. {hair[i].Entry.Label}: {hair[i].Slot.Name}");
        var answer = Ui.Ask("Numbers to remove, separated by commas (Enter keeps all): ");
        var chosen = answer.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.TryParse(x, out var n) ? n - 1 : -1)
            .Where(n => n >= 0 && n < hair.Count)
            .Select(n => hair[n])
            .ToList();
        foreach (var group in chosen.GroupBy(c => c.Entry))
            Remove(group.Key, group.Select(g => g.Slot).ToList());
    }

    public async Task<JArray> SaveAsync(Func<string, UObject> load, Func<UTexture2D, Task<string>> saveTexture, string textureFolder, string reportPath)
    {
        var materials = new JArray();
        var assigned = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in Entries)
        {
            foreach (var slot in entry.Slots)
            {
                var selected = Enum.GetValues<Channel>().ToDictionary(c => c, c => "Default_" + c);
                if (slot.Material != null && !slot.Removed)
                {
                    var styled = StyleTextures.GetValueOrDefault(slot.Material.Name) ?? new List<(string, string)>();
                    var textures = TextureFinder.Find(slot.Material, load, styled);
                    report.AppendLine($"[{entry.Label}] {slot.Name} -> {slot.Material.GetPathName()}");

                    foreach (var (parameter, texture) in textures.All)
                    {
                        var file = await saveTexture(texture);
                        report.AppendLine($"    texture {parameter} = {texture.Name}");
                        foreach (var pair in textures.Selected.Where(p => p.Value == texture))
                            if (file != null) selected[pair.Key] = file;
                    }

                    foreach (var color in textures.Colors)
                        report.AppendLine(string.Create(CultureInfo.InvariantCulture,
                            $"    color {color.Parameter} = {color.R:0.###} {color.G:0.###} {color.B:0.###}"));

                    if (selected[Channel.Diffuse] == "Default_Diffuse" &&
                        (slot.Name.Contains("hair", StringComparison.OrdinalIgnoreCase) ||
                         slot.Material.Name.Contains("hair", StringComparison.OrdinalIgnoreCase)))
                    {
                        var file = BakeColor(slot.Name, textures.Colors, textureFolder);
                        if (file != null) selected[Channel.Diffuse] = file;
                    }

                    foreach (var pair in selected) report.AppendLine($"    used {pair.Key} = {pair.Value}");
                }

                var key = string.Join("|", selected.Values);
                var name = slot.Name;
                for (var n = 2; assigned.TryGetValue(name, out var other) && other != key; n++)
                    name = $"{slot.Name[..Math.Min(slot.Name.Length, 60)]}_{n}";
                if (name != slot.Name) entry.Psk.Rename(slot.Index, name);
                assigned[name] = key;
                if (!listed.Add(name)) continue;

                if (!slot.Removed && selected[Channel.Diffuse] == "Default_Diffuse")
                    Ui.Warn($"  No diffuse texture exists on material {name} ({entry.Label})");

                var material = new JObject
                {
                    ["Name"] = name,
                    ["Swizzle"] = false,
                    ["UseSkinBoostColor"] = false
                };
                foreach (var pair in selected) material["JsonSelected" + pair.Key] = pair.Value;
                materials.Add(material);
            }

            entry.Psk.Save(entry.Path);
        }

        await File.WriteAllTextAsync(reportPath, report.ToString());
        return materials;
    }

    private static string BakeColor(string slot, List<(string Parameter, float R, float G, float B)> colors, string folder)
    {
        bool Has(string name, string word) => name.Contains(word, StringComparison.OrdinalIgnoreCase);
        var ordered = colors
            .Where(c => Has(c.Parameter, "color") || Has(c.Parameter, "tint"))
            .Where(c => !Has(c.Parameter, "emissive") && !Has(c.Parameter, "spec") && !Has(c.Parameter, "rim"))
            .OrderByDescending(c => Has(c.Parameter, "hair"))
            .ThenByDescending(c => Has(c.Parameter, "base") || Has(c.Parameter, "diffuse"))
            .ToList();
        if (ordered.Count == 0) return null;

        static byte Srgb(float linear)
        {
            var v = Math.Clamp(linear, 0f, 1f);
            return (byte)Math.Round(255 * (v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - 0.055f));
        }

        var color = ordered[0];
        var name = $"{slot}_Color_D";
        Png.SaveSolid(Path.Combine(folder, name + ".png"), Srgb(color.R), Srgb(color.G), Srgb(color.B));
        Ui.Warn($"  {slot} has no color texture, made a flat one from {color.Parameter}");
        return name;
    }
}
