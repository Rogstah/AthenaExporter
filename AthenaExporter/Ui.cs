namespace AthenaExporter;

internal static class Ui
{
    public static void Info(string text) => Write(text, ConsoleColor.Gray);
    public static void Ok(string text) => Write(text, ConsoleColor.Green);
    public static void Warn(string text) => Write(text, ConsoleColor.Yellow);
    public static void Error(string text) => Write(text, ConsoleColor.Red);

    public static string Ask(string prompt)
    {
        Console.Write(prompt);
        return Console.ReadLine()?.Trim() ?? "exit";
    }

    private static void Write(string text, ConsoleColor color)
    {
        Console.ForegroundColor = color;
        Console.WriteLine(text);
        Console.ResetColor();
    }
}
