using GtpsGuard.Commands;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.Commands;

public class CommandDispatcherTests
{
    private readonly ListLogger<CommandDispatcher> _logger = new();

    [Theory]
    [InlineData("ulang satu dua")]
    [InlineData("  ULANG   satu\tdua  ")]
    public void Command_receives_its_arguments_regardless_of_casing_and_spacing(string line)
    {
        Assert.Equal("satu+dua", Dispatcher(new EchoCommand()).Execute(line));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_line_does_nothing(string line)
    {
        Assert.Equal("", Dispatcher(new EchoCommand()).Execute(line));
    }

    [Fact]
    public void Mistyped_command_gets_a_suggestion()
    {
        Assert.Contains("\"ulang\"", Dispatcher(new EchoCommand()).Execute("ulnag"));
    }

    [Fact]
    public void Unknown_command_points_to_help()
    {
        Assert.Contains("help", Dispatcher(new EchoCommand()).Execute("xyzzy"));
    }

    [Fact]
    public void Help_lists_every_command_with_its_arguments_and_description()
    {
        var help = Dispatcher(new EchoCommand(), new BrokenCommand()).Execute("help");

        Assert.Contains("ulang [kata...]", help);
        Assert.Contains("mengulang kata", help);
        Assert.Contains("rusak", help);
        Assert.Contains("help", help);
    }

    [Fact]
    public void Failing_command_is_reported_and_logged_instead_of_ending_the_application()
    {
        var answer = Dispatcher(new BrokenCommand()).Execute("rusak");

        Assert.Contains("sebab asli", answer);
        Assert.Single(_logger.MessagesAt(LogLevel.Error));
    }

    private CommandDispatcher Dispatcher(params IGuardCommand[] commands) => new(commands, _logger);

    private sealed class EchoCommand : IGuardCommand
    {
        public string Name => "ulang";

        public string Arguments => "[kata...]";

        public string Description => "mengulang kata";

        public string Execute(IReadOnlyList<string> arguments) => string.Join('+', arguments);
    }

    private sealed class BrokenCommand : IGuardCommand
    {
        public string Name => "rusak";

        public string Arguments => "";

        public string Description => "selalu gagal";

        public string Execute(IReadOnlyList<string> arguments) => throw new InvalidOperationException("sebab asli");
    }
}
