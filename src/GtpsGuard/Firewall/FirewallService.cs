using GtpsGuard.Configuration;
using GtpsGuard.Hosting;
using GtpsGuard.Net;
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
        IFirewall firewall, AccessRules access, Func<GuardConfig> readConfig, Func<bool> isProtecting,
        Func<IReadOnlySet<int>> readRdpPorts, TimeProvider time, ILogger<FirewallService> logger,
        TimeSpan? writeEvery = null, TimeSpan? lookEvery = null)
        : base(time, logger)
    {
        _firewall = firewall;
        _sync = new FirewallSync(firewall, logger);
        _access = access;
        _readConfig = readConfig;
        _isProtecting = isProtecting;
        _readRdpPorts = readRdpPorts;
        _time = time;
        _logger = logger;
        _writeEvery = writeEvery ?? TimeSpan.FromSeconds(5);
        _lookEvery = lookEvery ?? TimeSpan.FromMinutes(1);
    }

    public FirewallStatus Status => Volatile.Read(ref _status);

    // sudah lihat mode monitor dan gak ada aturan yang tersisa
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
            _isClear = !_isProtecting() && _sync.Count == 0;
            Volatile.Write(ref _status, new FirewallStatus(_sync.Count, IsEffective: false, problem));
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

        var isDue = _wroteAt is not { } wroteAt || _time.GetElapsedTime(wroteAt) >= _writeEvery;
        if (!_isProtecting())
        {
            // melepas gak pakai nunggu, kecuali yang barusan gagal
            if (_written is not null || (_sync.Count > 0 && isDue))
                RemoveAll();
            _isClear = _sync.Count == 0;
            return;
        }

        _isClear = false;

        var config = _readConfig();
        var wanted = new Wanted(_access.Current.Blocked, config.Game.UdpPorts, config.Web.Ports);
        if (wanted == _written || !isDue)
            return;

        _wroteAt = _time.GetTimestamp();
        var rules = FirewallPlan.Create(wanted.Blocked, wanted.UdpPorts, wanted.TcpPorts, _readRdpPorts());
        var isComplete = _sync.Apply(rules);
        _written = isComplete ? wanted : null;
        Report(isComplete ? "" : "sebagian aturan ditolak Windows, dicoba lagi. Pastikan GTPS-GUARD jalan sebagai Administrator");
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

        Volatile.Write(ref _status, new FirewallStatus(_sync.Count, _isEffective, problem));
    }

    private sealed record Wanted(AddressSet Blocked, IReadOnlyList<int> UdpPorts, IReadOnlyList<int> TcpPorts);
}
