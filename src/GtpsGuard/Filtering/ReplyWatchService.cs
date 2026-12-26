using GtpsGuard.Configuration;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Filtering;

internal sealed class ReplyWatchService(
    IPacketDriver driver, UdpFilterHost host, Func<GuardConfig> readConfig, TimeProvider time,
    ILogger<ReplyWatchService> logger, TimeSpan? firstPause = null)
    : PacketLoopService(driver, kill: () => { }, time, logger, firstPause)
{
    private readonly TimeProvider _time = time;
    private string _lastProblem = "";

    protected override LoopPlan? ReadPlan()
    {
        var config = readConfig();
        if (!config.UdpFilter.Enabled)
            return null;

        var ports = string.Join(" or ", config.Game.UdpPorts.Select(port => $"udp.SrcPort == {port}"));
        return new LoopPlan($"outbound and udp and ({ports})", PortFlags.Sniff | PortFlags.ReceiveOnly);
    }

    protected override PacketLoop CreateLoop(LoopPlan plan, IPacketPort port) =>
        new(new ReplyWatcher(port, host.Flows, readConfig().Game.UdpPorts, _time).Run);

    protected override void OnIdle()
    {
    }

    protected override void OnRunning(LoopPlan plan) => _lastProblem = "";

    protected override void OnFailed(Exception error)
    {
        // kalau drivernya yang bermasalah, filternya sudah lapor
        if (error is DriverException || error.Message == _lastProblem)
            return;

        _lastProblem = error.Message;
        logger.LogError(
            "Balasan server game tidak bisa dibaca: {Problem}. Untuk sementara pengirim asing tidak dibuang", error.Message);
    }
}
