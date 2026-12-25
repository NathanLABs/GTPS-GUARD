using GtpsGuard.Logging;

namespace GtpsGuard.Terminal;

internal sealed class ConsoleOutput : ILineOutput
{
    // panjang "HH:mm:ss "
    private const int LevelPosition = 9;

    public void WriteLine(string line)
    {
        if (ColorOf(line) is { } color)
            Console.ForegroundColor = color;

        Console.Out.WriteLine(line);
        Console.ResetColor();
    }

    public void Flush() => Console.Out.Flush();

    public void Close()
    {
    }

    private static ConsoleColor? ColorOf(string line)
    {
        var level = line.AsSpan(Math.Min(LevelPosition, line.Length));

        if (level.StartsWith("[WARN]"))
            return ConsoleColor.Yellow;

        return level.StartsWith("[ERROR]") || level.StartsWith("[FATAL]") ? ConsoleColor.Red : null;
    }
}
