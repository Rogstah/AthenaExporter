using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Sound;
using Newtonsoft.Json.Linq;

namespace AthenaExporter;

internal sealed class EmoteExporter(GameSession session, string folderName) : CosmeticExporter(session, folderName)
{
    public override async Task RunAsync(string id)
    {
        var item = Json.Parse(FindCosmetic(id));
        var male = Load(First(item, "Animation"));
        var female = Load(First(item, "AnimationFemaleOverride"));
        male ??= female;
        if (male == null) throw new Exception("This item has no emote animation. Is it an EID?");

        var maleData = Json.Parse(male);
        var femaleData = female == null ? null : Json.Parse(female);
        var maleSequence = LoopSequence(male, maleData);
        var femaleSequence = female == null ? null : LoopSequence(female, femaleData);
        Styles.Report.Clear();
        if (!PrepareFolder()) return;

        MakeFolder("Animations");
        MakeFolder("Icons");
        MakeFolder("Sound", "Loop");
        MakeFolder("Sound", "Intro");

        await TryAsync($"Animation: {maleSequence.Name}", () => SaveAnimationAsync(maleSequence, codename + "_CMM"));
        if (femaleSequence != null && femaleSequence.GetPathName() != maleSequence.GetPathName())
            await TryAsync($"Female animation: {femaleSequence.Name}", () => SaveAnimationAsync(femaleSequence, codename + "_CMF"));

        await ExportIconsAsync("Icons", "T-Icon", item);
        await ExportSoundsAsync(id, femaleData == null ? new[] { maleData, item } : new[] { maleData, femaleData, item });

        var settings = BuildSettings(item);
        if (settings == null) problems.Add("Settings file was not created because an animation or loop sound is missing.");
        await FinishAsync(settings);
    }

    private JObject BuildSettings(JToken item)
    {
        var male = Path.Combine(source, "Animations", codename + "_CMM.psa");
        var female = Path.Combine(source, "Animations", codename + "_CMF.psa");
        if (!File.Exists(male) || Directory.GetFiles(Path.Combine(source, "Sound", "Loop"), "*.wav").Length == 0) return null;

        double Seconds(string psa) => Math.Round(Psk.Load(psa).AnimationLength() / 30.0, 6);
        var intro = Directory.GetFiles(Path.Combine(source, "Sound", "Intro"), "*.wav").FirstOrDefault();

        var settings = Details(item);
        settings["EID"] = "EID_" + codename;
        settings["MaleAnimationLength"] = Seconds(male);
        settings["FemaleAnimationLength"] = Seconds(File.Exists(female) ? female : male);
        settings["LoopSectionStart"] = 0;
        settings["LoopSoundStartTime"] = intro == null ? 0 : WavSeconds(intro);
        settings["SoundWavCompressionQuality"] = 60;
        return settings;
    }

    private static double WavSeconds(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        var header = reader.ReadBytes(44);
        var bytesPerSecond = BitConverter.ToInt32(header, 24) * BitConverter.ToInt16(header, 22) * (BitConverter.ToInt16(header, 34) / 8);
        return (double)BitConverter.ToInt32(header, 40) / bytesPerSecond;
    }

    private UObject LoopSequence(UObject asset, JToken data)
    {
        if (asset.ExportType != "AnimMontage") return asset;

        var track = Json.Find(data, "SlotAnimTracks").OfType<JArray>().SelectMany(a => a).FirstOrDefault();
        var segments = Json.Find(track, "AnimSegments").OfType<JArray>().SelectMany(a => a)
            .Select(s => (Start: (float?)s["StartPos"] ?? 0f, Path: Json.AssetPath(s["AnimReference"])))
            .Where(s => s.Path != null)
            .OrderBy(s => s.Start)
            .ToList();
        if (segments.Count == 0) throw new Exception($"{asset.Name} has no animation segments");

        var chosen = segments.FirstOrDefault(s => s.Path.Split('/', '.').Last().Contains("loop", StringComparison.OrdinalIgnoreCase)).Path;
        if (chosen == null)
        {
            var section = Json.Find(data, "CompositeSections").OfType<JArray>().SelectMany(a => a).FirstOrDefault(s =>
            {
                var name = (string)s["SectionName"] ?? "";
                return name.Contains("loop", StringComparison.OrdinalIgnoreCase) || name == (string)s["NextSectionName"];
            });
            var time = (float?)section?["LinkValue"] ?? 0f;
            chosen = segments.LastOrDefault(s => s.Start <= time + 0.01f).Path ?? segments[0].Path;
        }

        return Load(chosen) ?? throw new Exception($"Could not load the animation from {asset.Name}");
    }

    private async Task SaveAnimationAsync(UObject sequence, string name)
    {
        var folder = Path.Combine(source, "Animations");
        await SaveFirstAsync(sequence, Path.Combine(folder, name + ".psa"), ".psa");
        await File.WriteAllTextAsync(Path.Combine(folder, name + ".json"), Json.Package(sequence));
    }

    private async Task ExportSoundsAsync(string id, IEnumerable<JToken> roots)
    {
        var found = SoundGraph.Walk(roots, Load);
        if (found.Count == 0) found = SoundGraph.Search(game, id[(id.IndexOf('_') + 1)..], Load);
        var waves = found.Select(f => f.Wave).ToList();
        if (waves.Count == 0)
        {
            var name = Ui.Ask("No sound was found for this emote. SoundWave asset name (Enter to skip): ");
            if (name.Length == 0 || Load(game.FindAsset(name)) is not USoundWave { ExportType: "SoundWave" } manual)
            {
                problems.Add("No loop sound. UFMT requires one .wav in Sound\\Loop.");
                return;
            }

            waves.Add(manual);
        }

        waves = waves.GroupBy(w => w.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        var standard = waves.Where(w => !w.Name.Contains("Juno", StringComparison.OrdinalIgnoreCase)).ToList();
        if (standard.Count > 0) waves = standard;

        bool Named(USoundWave w, string word) => w.Name.Contains(word, StringComparison.OrdinalIgnoreCase);

        var intros = waves.Where(w => Named(w, "intro")).ToList();
        var loops = waves.Where(w => Named(w, "loop") && !Named(w, "intro")).ToList();
        if (loops.Count == 0) loops = waves.Except(intros).ToList();

        var loop = loops.Count == 1 ? loops[0] : Choose(waves, "Loop sound", true);
        var intro = intros.Count == 1 ? intros[0] : intros.Count > 1 ? Choose(intros, "Intro sound", false) : null;
        if (intro == loop) intro = null;

        await TryAsync($"Loop sound: {loop.Name}", () => Audio.SaveWavAsync(loop, Path.Combine(source, "Sound", "Loop", loop.Name + ".wav")));
        if (intro != null)
            await TryAsync($"Intro sound: {intro.Name}", () => Audio.SaveWavAsync(intro, Path.Combine(source, "Sound", "Intro", intro.Name + ".wav")));
    }

    private static USoundWave Choose(List<USoundWave> waves, string label, bool required)
    {
        Ui.Info($"\n{label} candidates:");
        for (var i = 0; i < waves.Count; i++) Ui.Info($"  {i + 1}. {waves[i].Name}");

        while (true)
        {
            var answer = Ui.Ask(required ? $"{label} number: " : $"{label} number (Enter for none): ");
            if (int.TryParse(answer, out var number) && number >= 1 && number <= waves.Count) return waves[number - 1];
            if (!required && answer.Length == 0) return null;
            if (answer == "exit") throw new Exception("Cancelled");
        }
    }
}
