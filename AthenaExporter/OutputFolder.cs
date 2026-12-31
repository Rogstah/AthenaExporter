namespace AthenaExporter;

internal static class OutputFolder
{
    private static readonly string Saved = Path.Combine(AppContext.BaseDirectory, "output_path.txt");

    public static string Current { get; private set; }

    public static void Select(bool change)
    {
        var previous = File.Exists(Saved) ? File.ReadAllText(Saved).Trim() : "";
        while (true)
        {
            if (previous.Length > 0) Ui.Info($"\nOutput folder: {previous}");
            var answer = Ui.Ask(previous.Length > 0
                ? "New output folder (Enter to keep): "
                : "\nOutput folder for all exports (full path, you can drag a folder here): ").Trim('"', ' ');
            if (answer.Equals("exit", StringComparison.OrdinalIgnoreCase)) Environment.Exit(0);
            if (answer.Length == 0) answer = previous;

            if (answer.Length == 0 || !Path.IsPathFullyQualified(answer))
            {
                Ui.Error("Enter a full path, for example C:\\FortniteExports");
                continue;
            }

            try
            {
                Current = Directory.CreateDirectory(answer).FullName;
                File.WriteAllText(Saved, Current);
                return;
            }
            catch (Exception ex)
            {
                Ui.Error(ex.Message);
                if (!change) previous = "";
            }
        }
    }
}
