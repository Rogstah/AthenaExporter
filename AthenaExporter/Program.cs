using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace AthenaExporter;

internal static class Program
{
    public static readonly LoggingLevelSwitch LogLevel = new(LogEventLevel.Error);

    private static async Task<int> Main()
    {
        Console.Title = "AthenaExporter";
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        Log.Logger = new LoggerConfiguration().MinimumLevel.ControlledBy(LogLevel).WriteTo.Console().CreateLogger();

        try
        {
            Ui.Info("AthenaExporter");
            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "CUE4Parse-Natives.dll")))
                Ui.Warn("CUE4Parse-Natives.dll is missing, lobby animations will fail.");

            OutputFolder.Select(false);
            var game = await GameSession.OpenAsync();
            while (true)
            {
                Ui.Info("\nCosmetics:\n\n  1. Emote\n  2. Skin\n  3. Pickaxe\n  4. Change output folder\n  0. Exit");
                var choice = Ui.Ask("\nSelect: ").ToLowerInvariant();
                if (choice is "0" or "exit") return 0;

                if (choice == "4")
                {
                    OutputFolder.Select(true);
                    continue;
                }

                var kind = choice switch
                {
                    "1" or "emote" => "EID",
                    "2" or "skin" => "CID",
                    "3" or "pickaxe" => "PID",
                    _ => null
                };
                if (kind == null) continue;

                var id = Ui.Ask($"\n{kind} (or back): ");
                if (id.Length == 0 || id.Equals("back", StringComparison.OrdinalIgnoreCase)) continue;
                if (id.Equals("exit", StringComparison.OrdinalIgnoreCase)) return 0;

                var codename = Ui.Ask("Codename: ");
                if (codename.Length is 0 or > 30 || codename.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
                {
                    Ui.Error("Codename must be 1-30 characters: A-Z, 0-9 and _");
                    continue;
                }

                try
                {
                    CosmeticExporter exporter = kind switch
                    {
                        "EID" => new EmoteExporter(game, codename),
                        "CID" => new SkinExporter(game, codename),
                        _ => new PickaxeExporter(game, codename)
                    };
                    await exporter.RunAsync(id);
                }
                catch (Exception ex)
                {
                    Ui.Error(ex.Message);
                }
            }
        }
        catch (Exception ex)
        {
            Ui.Error(ex.ToString());
            Ui.Ask("Press Enter to close");
            return 1;
        }
    }
}
