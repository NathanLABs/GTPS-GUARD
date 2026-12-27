using GtpsGuard.Configuration;
using GtpsGuard.Hosting;
using GtpsGuard.Protection;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Firewall;

// cuma layanan ini yang boleh ngubah firewall
internal sealed class FirewallService : SupervisedService
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(100);
    private readonly IFirewall _firewall;
    private readonly FirewallSync _sync;
    private readonly AccessRules _access;
    private readonly Func<GuardConfig> _readConfig;
    private readonly Func<bool> _isProtecting;
    private readonly Func<bool> _isWebOpen;
    private readonly Func<IReadOnlySet<int>> _readRdpPorts;
    private readonly TimeProvider _time;
    private readonly ILogger<FirewallService> _logger;
    private readonly TimeSpan _writeEvery;
    private readonly TimeSpan _lookEvery;

    private FirewallStatus _status = new(Rules: 0, IsEffective: true);
    private Wanted? _written;
    private long? _wroteAt;
    private long? _stateReadAt;
    private bool _isEffective = true;
    private bool _isStarted;
    private volatile bool _isClear;
    private string _lastError = "";

    public FirewallService(
        IFirewall firewall, AccessRules access, Func<GuardConfig> readConfig, Func<bool> isProtecting, Func<bool> isWebOpen,
        Func<IReadOnlySet<int>> readRdpPorts, TimeProvider time, ILogger<FirewallService> logger,
        TimeSpan? writeEvery = null, TimeSpan? lookEvery = null)
        : base(time, logger)
    {
        _firewall = firewall;
        _sync = new FirewallSync(firewall, logger);
        _access = access;
        _readConfig = readConfig;
        _isProtecting = isProtecting;
        _isWebOpen = isWebOpen;
        _readRdpPorts = readRdpPorts;
        _time = time;
        _logger = logger;
        _writeEvery = writeEvery ?? TimeSpan.FromSeconds(5);
        _lookEvery = lookEvery ?? TimeSpan.FromMinutes(1);
    }

    public FirewallStatus Status => Volatile.Read(ref _status);

    // sudah lihat mode monitor dan gak ada aturan blokir yang tersisa
    public bool IsClear => _isClear;

    protected override async Task RunAsync(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            var pause = Try(Update) ? CheckEvery : _writeEvery;
            await Task.Delay(pause, _time, stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        Try(RemoveAll);
    }

    private bool Try(Action work)
    {
        try
        {
            work();
            _lastError = "";
            return true;
        }
        catch (Exception error)
        {
            var problem = Wording.Reason(error);
            _isClear = !_isProtecting() && _sync.Blocking == 0;
            Volatile.Write(ref _status, new FirewallStatus(_sync.Blocking, IsEffective: false, problem));
            if (problem != _lastError)
                _logger.LogError("Windows Firewall tidak bisa dipakai: {Problem}. Ban lewat firewall belum berlaku", problem);

            _lastError = problem;
            return false;
        }
    }

    private void RemoveLeftovers()
    {
        var removed = _sync.RemoveAll();
        if (removed > 0)
            _logger.LogInformation("{Count} aturan firewall sisa dari sebelumnya sudah dihapus", removed);

        if (_sync.Count > 0)
        {
            _logger.LogWarning(
                "Masih ada {Count} aturan firewall sisa dari sebelumnya. Tutup GTPS-GUARD, lalu jalankan lagi sebagai Administrator supaya sisanya terhapus",
                _sync.Count);
        }

        Report();
    }

    private void Update()
    {
        if (!_isStarted)
        {
            RemoveLeftovers();
            _isStarted = true;
        }

        if (_stateReadAt is not { } readAt || _time.GetElapsedTime(readAt) >= _lookEvery)
        {
            _isEffective = _firewall.ReadState().IsEffective;
            _stateReadAt = _time.GetTimestamp();

            // misalnya ada yang klik Restore Defaults di Windows Firewall
            if (_sync.ForgetMissing())
                _written = null;
            Report();
        }

        var wanted = ReadWanted();
        _isClear = !wanted.IsProtecting && _sync.Blocking == 0;
        if (wanted == _written)
            return;

        var rules = Plan(wanted);
        if (rules.Count > 0 || _sync.Count > 0)
        {
            // melepas blokir gak pakai nunggu, kecuali yang barusan gagal
            var isReleasing = !wanted.IsProtecting && _written is { IsProtecting: true };
            var isDue = _wroteAt is not { } wroteAt || _time.GetElapsedTime(wroteAt) >= _writeEvery;
            if (!isDue && !isReleasing)
                return;

            _wroteAt = _time.GetTimestamp();
        }

        var isComplete = _sync.Apply(rules);
        _written = isComplete ? wanted : null;
        _isClear = !wanted.IsProtecting && _sync.Blocking == 0;
        Report(isComplete ? "" : "sebagian aturan ditolak Windows, dicoba lagi. Pastikan GTPS-GUARD jalan sebagai Administrator");
    }

    private Wanted ReadWanted()
    {
        var config = _readConfig();
        var isProtecting = _isProtecting();
        var isWebOpen = _isWebOpen();
        return new Wanted(
            isProtecting, isWebOpen,
            isProtecting ? _access.Current : null,
            string.Join(',', config.Game.UdpPorts), string.Join(',', config.Web.Ports),
            isWebOpen && config.Web.Upstream.IsLoopback ? config.Web.Upstream.Port : null);
    }

    private IReadOnlyList<FirewallRule> Plan(Wanted wanted)
    {
        var config = _readConfig();
        var rdpPorts = _readRdpPorts();
        var rules = new List<FirewallRule>();
        if (wanted.IsWebOpen)
            rules.AddRange(FirewallPlan.AllowWeb(Environment.ProcessPath!, config.Web.Ports, rdpPorts));

        if (wanted.Access is { } access)
        {
            rules.AddRange(FirewallPlan.Create(
                access.Blocked, config.Game.UdpPorts, config.Web.Ports, rdpPorts, access.BlockedFromWeb));
            if (wanted.UpstreamPort is { } port)
                rules.AddRange(FirewallPlan.CloseUpstream(port, config.Web.Ports, rdpPorts));
        }

        return rules;
    }

    private void RemoveAll()
    {
        _written = null;
        _wroteAt = _time.GetTimestamp();
        _sync.RemoveAll();
        Report();
    }

    private void Report(string problem = "")
    {
        if (problem.Length == 0 && _sync.Count > 0 && _written is null)
            problem = $"{_sync.Count} aturan belum bisa dihapus. Jalankan GTPS-GUARD sebagai Administrator";

        Volatile.Write(ref _status, new FirewallStatus(_sync.Blocking, _isEffective, problem));
    }

    private sealed record Wanted(
        bool IsProtecting, bool IsWebOpen, AccessLists? Access, string UdpPorts, string WebPorts, int? UpstreamPort);
}
