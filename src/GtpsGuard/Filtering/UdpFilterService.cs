using GtpsGuard.Configuration;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Filtering;

internal sealed class UdpFilterService(
    IPacketDriver driver, UdpFilterHost host, Func<GuardConfig> readConfig, Func<bool> isProtecting, Action kill,
    TimeProvider time, ILogger<UdpFilterService> logger, TimeSpan? firstPause = null, TimeSpan? healthyAfter = null)
    : PacketLoopService(driver, kill, time, logger, firstPause, healthyAfter)
{
    private readonly TimeProvider _time = time;
    private string _lastProblem = "";

    protected override LoopPlan? ReadPlan()
    {
        var config = readConfig();
        if (!config.UdpFilter.Enabled)
            return null;

        var ports = string.Join(" or ", config.Game.UdpPorts.Select(port => $"udp.DstPort == {port}"));
        return new LoopPlan(
            $"inbound and udp and ({ports})", isProtecting() ? PortFlags.Divert : PortFlags.Sniff | PortFlags.ReceiveOnly);
    }

    protected override PacketLoop CreateLoop(LoopPlan plan, IPacketPort port)
    {
        var isBlocking = plan.Flags == PortFlags.Divert;
        var pump = new PacketPump(port, host, isBlocking, _time);
        return new PacketLoop(pump.Run, isBlocking ? () => pump.TimeAway : null);
    }

    protected override void OnIdle()
    {
        _lastProblem = "";
        host.Status = new FilterStatus(FilterState.TurnedOff);
    }

    protected override void OnRunning(LoopPlan plan)
    {
        if (_lastProblem.Length > 0)
            logger.LogInformation("Filter UDP jalan lagi");

        _lastProblem = "";
        host.IsDriverUsable = true;
        host.Status = new FilterStatus(plan.Flags == PortFlags.Divert ? FilterState.Blocking : FilterState.Watching);
    }

    protected override void OnFailed(Exception error)
    {
        var solution = (error as DriverException)?.Solution ?? "";
        host.IsDriverUsable = false;
        host.Status = new FilterStatus(FilterState.Failed, error.Message, solution);

        // dicoba terus, tapi gak usah ditulis berulang-ulang
        if (error.Message == _lastProblem)
            return;

        _lastProblem = error.Message;
        logger.Log(
            isProtecting() ? LogLevel.Error : LogLevel.Warning,
            "Filter UDP tidak jalan: {Problem}. Trafik game tetap lewat tanpa disaring. {Solution}", error.Message, solution);
    }

    protected override void OnStuck() => host.StartFresh();

    protected override void OnClosed() => host.Status = new FilterStatus(FilterState.Starting);
}
