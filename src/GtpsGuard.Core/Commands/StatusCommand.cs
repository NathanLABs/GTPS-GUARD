namespace GtpsGuard.Commands;

public sealed class StatusCommand(Func<GuardStatus> readStatus) : IGuardCommand
{
    public string Name => "status";

    public string Arguments => "";

    public string Description => "menampilkan trafik dan keadaan server";

    public string Execute(IReadOnlyList<string> arguments) => StatusText.Full(readStatus());
}
