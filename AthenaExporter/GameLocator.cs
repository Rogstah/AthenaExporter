using System.Diagnostics;
using CUE4Parse.UE4.Versions;
using Newtonsoft.Json.Linq;

namespace AthenaExporter;

internal static class GameLocator
{
    public static string FindPaks()
    {
        var saved = Path.Combine(AppContext.BaseDirectory, "paks_path.txt");
        if (File.Exists(saved))
        {
            var path = File.ReadAllText(saved).Trim();
            if (Directory.Exists(path)) return path;
        }

        var launcher = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "UnrealEngineLauncher", "LauncherInstalled.dat");
        if (File.Exists(launcher))
        {
            var list = JObject.Parse(File.ReadAllText(launcher))["InstallationList"] as JArray ?? new JArray();
            var entry = list.FirstOrDefault(x => (string)x["AppName"] == "Fortnite");
            if (entry != null)
            {
                var path = Path.GetFullPath(Path.Combine((string)entry["InstallLocation"], "FortniteGame", "Content", "Paks"));
                if (Directory.Exists(path)) return path;
            }
        }

        var manual = Ui.Ask("Fortnite was not found. Full path to FortniteGame\\Content\\Paks: ").Trim('"');
        if (!Directory.Exists(manual)) throw new DirectoryNotFoundException("That folder does not exist.");
        File.WriteAllText(saved, manual);
        return manual;
    }

    public static List<EGame> VersionCandidates(string paks)
    {
        var candidates = new List<EGame>();
        var forced = Path.Combine(AppContext.BaseDirectory, "ue_version.txt");
        if (File.Exists(forced) && Enum.TryParse(File.ReadAllText(forced).Trim(), out EGame chosen)) return new List<EGame> { chosen };
        var exe = Path.GetFullPath(Path.Combine(paks, "..", "..", "Binaries", "Win64", "FortniteClient-Win64-Shipping.exe"));
        if (File.Exists(exe))
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            var name = $"GAME_UE{info.FileMajorPart}_{info.FileMinorPart}";
            if (info.FileMajorPart is 5 or 6 && Enum.TryParse(name, out EGame detected)) candidates.Add(detected);
        }

        foreach (var fallback in new[] { EGame.GAME_UE6_0, EGame.GAME_UE5_9, EGame.GAME_UE5_8, EGame.GAME_UE5_7, EGame.GAME_UE5_6 })
            if (!candidates.Contains(fallback)) candidates.Add(fallback);

        return candidates;
    }
}
