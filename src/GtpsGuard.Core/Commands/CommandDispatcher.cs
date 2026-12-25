using Microsoft.Extensions.Logging;

namespace GtpsGuard.Commands;

/// <summary>Menerima satu baris perintah dan mengembalikan jawabannya sebagai teks.</summary>
public sealed class CommandDispatcher(IEnumerable<IGuardCommand> commands, ILogger<CommandDispatcher> logger)
{
    private const string HelpName = "help";

    private readonly List<IGuardCommand> _commands = [.. commands];

    public string Execute(string line)
    {
        var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return "";

        if (words[0].Equals(HelpName, StringComparison.OrdinalIgnoreCase))
            return Help();

        var command = _commands.Find(c => c.Name.Equals(words[0], StringComparison.OrdinalIgnoreCase));
        if (command is null)
            return DescribeUnknown(words[0]);

        try
        {
            return command.Execute(words[1..]);
        }
        catch (Exception error)
        {
            logger.LogError(error, "Perintah {Command} gagal", command.Name);
            return $"Perintah {command.Name} gagal: {error.Message}";
        }
    }

    private string Help()
    {
        var rows = _commands
            .Select(c => (Usage: $"{c.Name} {c.Arguments}".TrimEnd(), c.Description))
            .Append((Usage: HelpName, Description: "menampilkan daftar ini"))
            .ToList();
        var width = rows.Max(r => r.Usage.Length);

        return string.Join(
            Environment.NewLine,
            rows.Select(r => $"  {r.Usage.PadRight(width)}   {r.Description}").Prepend("Perintah yang tersedia:"));
    }

    private string DescribeUnknown(string name)
    {
        var suggestion = Suggestion.Closest(name, [.. _commands.Select(c => c.Name), HelpName]);
        return suggestion is null
            ? $"Perintah \"{name}\" tidak dikenal. Ketik help untuk melihat daftar perintah."
            : $"Perintah \"{name}\" tidak dikenal. Maksud Anda \"{suggestion}\"?";
    }
}
