using System.IO.Pipes;
using GtpsGuard.Commands;
using GtpsGuard.Control;
using GtpsGuard.Tests.App.Web;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.App.Control;

public sealed class ControlServiceTests : IAsyncLifetime
{
    private readonly string _name = $"GTPS-GUARD-tes-{Guid.NewGuid():N}";
    private readonly ListLogger<ControlService> _logger = new();
    private readonly ControlService _service;

    public ControlServiceTests() => _service = new ControlService(
        new CommandDispatcher([new EchoCommand()], new ListLogger<CommandDispatcher>()), TimeProvider.System, _logger, _name);

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _service.StartAsync(Cancelled);

    public async ValueTask DisposeAsync()
    {
        await _service.StopAsync(CancellationToken.None);
        _service.Dispose();
    }

    [Fact]
    public async Task Commands_are_answered_in_order_and_noted_in_the_log()
    {
        await using var pipe = await ConnectAsync();

        Assert.Equal("halo ä 🌱", await AskAsync(pipe, "gema halo ä 🌱"));
        Assert.Equal(new string('x', 200_000), await AskAsync(pipe, "gema panjang"));
        Assert.Contains("tidak dikenal", await AskAsync(pipe, "ngawur"));
        Assert.Contains("Perintah dari jendela lain: gema panjang", _logger.MessagesAt(LogLevel.Information));
    }

    [Fact]
    public async Task Several_windows_can_be_open_and_a_closed_one_makes_room()
    {
        var pipes = new List<NamedPipeClientStream>();
        for (var i = 0; i < 4; i++)
        {
            pipes.Add(await ConnectAsync());
            Assert.Equal($"{i}", await AskAsync(pipes[i], $"gema {i}"));
        }

        await Assert.ThrowsAsync<TimeoutException>(() => ControlPipe.ConnectAsync(_name, TimeSpan.FromMilliseconds(300), Cancelled));
        await pipes[0].DisposeAsync();
        await using var next = await ConnectAsync();
        Assert.Equal("lagi", await AskAsync(next, "gema lagi"));
        foreach (var pipe in pipes)
            await pipe.DisposeAsync();
    }

    [Fact]
    public async Task Broken_visitor_does_not_stop_the_service()
    {
        await using (var pipe = await ConnectAsync())
        {
            await pipe.WriteAsync(new byte[] { 255, 255, 255, 127 }, Cancelled);
            Assert.Null(await ControlPipe.ReadAsync(pipe, Cancelled));
        }

        await using var next = await ConnectAsync();
        Assert.Equal("masih jalan", await AskAsync(next, "gema masih jalan"));
    }

    [Fact]
    public async Task Windows_that_close_right_away_do_not_disturb_the_others()
    {
        await using var open = await ConnectAsync();
        for (var i = 0; i < 300; i++)
            await (await ConnectAsync()).DisposeAsync();

        await using var next = await ConnectAsync();
        Assert.Equal("masih jalan", await AskAsync(next, "gema masih jalan"));
        Assert.Equal("yang ini juga", await AskAsync(open, "gema yang ini juga"));
        Assert.Empty(_logger.MessagesAt(LogLevel.Error));
    }

    [Fact]
    public async Task Nobody_else_can_take_the_name_while_it_is_in_use()
    {
        await using var pipe = await ConnectAsync();
        Assert.ThrowsAny<Exception>(() => ControlPipe.Listen(_name, isFirst: true).Dispose());
    }

    private Task<NamedPipeClientStream> ConnectAsync() => ControlPipe.ConnectAsync(_name, TimeSpan.FromSeconds(5), Cancelled);

    private static async Task<string?> AskAsync(Stream pipe, string line)
    {
        await ControlPipe.WriteAsync(pipe, line, Cancelled);
        return await ControlPipe.ReadAsync(pipe, Cancelled);
    }

    private sealed class EchoCommand : IGuardCommand
    {
        public string Name => "gema";

        public string Arguments => "";

        public string Description => "";

        public string Execute(IReadOnlyList<string> arguments) =>
            arguments is ["panjang"] ? new string('x', 200_000) : string.Join(' ', arguments);
    }
}
