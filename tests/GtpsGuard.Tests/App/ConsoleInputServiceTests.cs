using System.Collections.Concurrent;
using GtpsGuard.Commands;
using GtpsGuard.Terminal;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.App;

public class ConsoleInputServiceTests
{
    private readonly ConcurrentQueue<string> _answers = [];

    [Fact]
    public async Task Ctrl_z_at_the_keyboard_does_not_switch_off_the_commands()
    {
        await Run(isKeyboard: true, null, "help", null, "help");

        Assert.True(SpinWait.SpinUntil(() => _answers.Count == 2, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task End_of_redirected_input_ends_the_reading()
    {
        var reads = await Run(isKeyboard: false, "help", null, "help");

        Assert.True(SpinWait.SpinUntil(() => _answers.Count == 1, TimeSpan.FromSeconds(5)));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(2, reads.Count);
    }

    private async Task<ConcurrentQueue<string?>> Run(bool isKeyboard, params string?[] lines)
    {
        var pending = new BlockingCollection<string?>();
        foreach (var line in lines)
            pending.Add(line, TestContext.Current.CancellationToken);

        var reads = new ConcurrentQueue<string?>();
        var service = new ConsoleInputService(
            new CommandDispatcher([], new ListLogger<CommandDispatcher>()),
            () =>
            {
                var line = pending.Take();
                reads.Enqueue(line);
                return line;
            },
            isKeyboard, _answers.Enqueue, new ListLogger<ConsoleInputService>());

        await service.StartAsync(TestContext.Current.CancellationToken);
        return reads;
    }
}
