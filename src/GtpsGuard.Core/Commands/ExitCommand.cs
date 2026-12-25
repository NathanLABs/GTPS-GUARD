namespace GtpsGuard.Commands;

public sealed class ExitCommand(Action stop) : IGuardCommand
{
    public string Name => "exit";

    public string Arguments => "";

    public string Description => "menghentikan GTPS-GUARD";

    public string Execute(IReadOnlyList<string> arguments)
    {
        stop();
        return "GTPS-GUARD sedang berhenti.";
    }
}
