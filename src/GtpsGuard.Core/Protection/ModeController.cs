using GtpsGuard.Configuration;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Protection;

public enum ConfirmResult
{
    Confirmed,
    AlreadyConfirmed,
    NotProtecting
}

public sealed class ModeController
{
    public static readonly TimeSpan TimeToConfirm = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan TimeToSettle = TimeSpan.FromSeconds(30);
    private const int FewestPlayersToCompare = 10;

    private readonly Func<GuardConfig> _readConfig;
    private readonly StateStore _state;
    private readonly TimeProvider _time;
    private readonly ILogger<ModeController> _logger;
    private readonly Lock _lock = new();

    private volatile GuardMode _current;
    private long? _unconfirmedSince;
    private string _unconfirmedLimits = "";
    private int? _playersBefore;
    private int? _players;

    public ModeController(
        Func<GuardConfig> readConfig, DateTimeOffset configWrittenAt, StateStore state, TimeProvider time,
        ILogger<ModeController> logger)
    {
        _readConfig = readConfig;
        _state = state;
        _time = time;
        _logger = logger;

        // yang diputuskan paling akhir yang menang: perintah atau config
        var configured = readConfig().Mode;
        var isConfigNewer = configured == GuardMode.Monitor || configWrittenAt > state.Current.ChosenAt;
        if (state.Current.ChosenMode is not null && state.Current.ConfigModeThen != configured && isConfigNewer)
            Save(s => s with { ChosenMode = null });

        var mode = state.Current.ChosenMode ?? configured;
        _current = state.IsDamaged ? GuardMode.Monitor : mode;
        AskIfNotConfirmed();
    }

    public GuardMode Current => _current;

    // null = pilihan terakhir tersimpan, jadi masih ada setelah restart
    public ConfigProblem? SaveProblem { get; private set; }

    public TimeSpan? ConfirmTimeLeft
    {
        get
        {
            lock (_lock)
                return _unconfirmedSince is { } since ? TimeToConfirm - _time.GetElapsedTime(since) : null;
        }
    }

    public void Switch(GuardMode mode)
    {
        lock (_lock)
            Apply(mode);
    }

    public void FollowConfig(GuardMode modeBefore)
    {
        var mode = _readConfig().Mode;
        if (mode != modeBefore)
            Switch(mode);

        CheckLimits();
    }

    // batas yang belum pernah dikonfirmasi harus dicoba dulu
    public void CheckLimits()
    {
        lock (_lock)
            AskIfNotConfirmed();
    }

    public ConfirmResult Confirm()
    {
        lock (_lock)
        {
            if (Current != GuardMode.Protect)
                return ConfirmResult.NotProtecting;

            if (_unconfirmedSince is null)
                return ConfirmResult.AlreadyConfirmed;

            _unconfirmedSince = null;
            Save(state => state with { ConfirmedLimits = DescribeLimits() });
            _logger.LogInformation("Mode protect dikonfirmasi");
            return ConfirmResult.Confirmed;
        }
    }

    public void Tick(int? players)
    {
        lock (_lock)
        {
            _players = players;
            if (FindReasonToStop(players) is not { } reason)
                return;

            _logger.LogWarning("Kembali ke mode monitor: {Reason}", reason);
            Apply(GuardMode.Monitor);
        }
    }

    private string? FindReasonToStop(int? players)
    {
        if (_unconfirmedSince is not { } since)
            return null;

        var elapsed = _time.GetElapsedTime(since);
        if (elapsed >= TimeToConfirm)
            return $"mode protect tidak dikonfirmasi dalam {Wording.Duration(TimeToConfirm)}";

        return elapsed > TimeToSettle && _playersBefore >= FewestPlayersToCompare && players < _playersBefore / 2
            ? $"jumlah pemain turun dari {_playersBefore} menjadi {players} setelah protect menyala"
            : null;
    }

    private void Apply(GuardMode mode)
    {
        // ganti dulu baru simpan, biar panic gak nunggu disk
        _current = mode;
        Save(state => state with { ChosenMode = mode, ConfigModeThen = _readConfig().Mode, ChosenAt = _time.GetUtcNow() });
        AskIfNotConfirmed();
    }

    private void AskIfNotConfirmed()
    {
        var limits = DescribeLimits();
        if (Current != GuardMode.Protect || _state.Current.ConfirmedLimits == limits)
        {
            _unconfirmedSince = null;
            return;
        }

        if (_unconfirmedSince is not null && _unconfirmedLimits == limits)
            return;

        _unconfirmedSince = _time.GetTimestamp();
        _unconfirmedLimits = limits;
        _playersBefore = _players;
    }

    // semua yang kalau salah isi bisa bikin pemain gak bisa masuk
    private string DescribeLimits()
    {
        var config = _readConfig();
        var filter = config.UdpFilter;
        var web = config.Web;
        return DescribeGameLimits(config, filter) + (web.Enabled
            ? $"; web {string.Join(',', web.Ports)} ke {web.Upstream}, per ip {web.Limits.RequestsPerSecondPerIp} request, "
                + $"{web.Limits.LoginsPerSecondPerIp} login, {web.Limits.AssetsPerSecondPerIp} aset, {web.Limits.ConnectionsPerIp} koneksi; "
                + $"alamat login {string.Join(' ', web.LoginPaths.Paths)}; program diblokir {string.Join(' ', web.BlockedUserAgents.Parts)}"
            : "");
    }

    private static string DescribeGameLimits(GuardConfig config, UdpFilterConfig filter) => filter.Enabled
            ? $"udp {string.Join(',', config.Game.UdpPorts)}; slot {config.Game.Slots}; "
                + $"per ip {filter.PacketsPerSecondPerIp} paket, {filter.KilobytesPerSecondPerIp} KB, {filter.ConnectionsPerIp} koneksi"
            : "tanpa filter udp";

    private void Save(Func<GuardState, GuardState> change)
    {
        SaveProblem = _state.Change(change);
        if (SaveProblem is not null)
            _logger.LogWarning("Keadaan tidak bisa disimpan: {Problem}", SaveProblem);
    }
}
