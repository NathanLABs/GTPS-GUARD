namespace GtpsGuard.Commands;

public interface IGuardCommand
{
    string Name { get; }

    string Arguments { get; }

    string Description { get; }

    string Execute(IReadOnlyList<string> arguments);
}
