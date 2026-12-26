using GtpsGuard.Configuration;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Protection;

public sealed record ModeStatus(GuardMode Mode, int Generation);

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

    private ModeStatus _current;
    private long? _unconfirmedSince;
    private int? _playersBefore;

    public ModeController(
        Func<GuardConfig> readConfig, StateStore state, TimeProvider time, ILogger<ModeController> logger)
    {
        _readConfig = readConfig;
        _state = state;
        _time = time;
        _logger = logger;

        // yang diputuskan paling akhir yang menang: perintah atau config
        var configured = readConfig().Mode;
        if (state.Current is { ChosenMode: not null } saved && saved.ConfigModeThen != configured)
            Save(s => s with { ChosenMode = null });

        var mode = state.Current.ChosenMode ?? configured;
        _current = new ModeStatus(state.IsDamaged ? GuardMode.Monitor : mode, Generation: 0);
        AskIfNotConfirmed();
    }

    public event Action? Changed;

    public ModeStatus Current => Volatile.Read(ref _current);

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
        bool isChanged;
        lock (_lock)
            isChanged = Apply(mode);

        if (isChanged)
            Changed?.Invoke();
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
            if (Current.Mode != GuardMode.Protect)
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
        string? reason;
        lock (_lock)
        {
            reason = FindReasonToStop(players);
            if (reason is null)
                return;

            _logger.LogWarning("Kembali ke mode monitor: {Reason}", reason);
            Apply(GuardMode.Monitor);
        }

        Changed?.Invoke();
    }

    private string? FindReasonToStop(int? players)
    {
        if (_unconfirmedSince is not { } since)
        {
            if (Current.Mode == GuardMode.Monitor)
                _playersBefore = players;
            return null;
        }

        var elapsed = _time.GetElapsedTime(since);
        if (elapsed >= TimeToConfirm)
            return $"mode protect tidak dikonfirmasi dalam {Wording.Duration(TimeToConfirm)}";

        return elapsed > TimeToSettle && _playersBefore >= FewestPlayersToCompare && players < _playersBefore / 2
            ? $"jumlah pemain turun dari {_playersBefore} menjadi {players} setelah protect menyala"
            : null;
    }

    private bool Apply(GuardMode mode)
    {
        Save(state => state with { ChosenMode = mode, ConfigModeThen = _readConfig().Mode });
        if (mode == Current.Mode)
            return false;

        Volatile.Write(ref _current, new ModeStatus(mode, Current.Generation + 1));
        AskIfNotConfirmed();
        return true;
    }

    private void AskIfNotConfirmed()
    {
        var isAsking = Current.Mode == GuardMode.Protect && _state.Current.ConfirmedLimits != DescribeLimits();
        _unconfirmedSince = isAsking ? _unconfirmedSince ?? _time.GetTimestamp() : null;
    }

    // semua yang kalau salah isi bisa bikin pemain gak bisa masuk
    private string DescribeLimits()
    {
        var config = _readConfig();
        var filter = config.UdpFilter;
        return filter.Enabled
            ? $"udp {string.Join(',', config.Game.UdpPorts)}; slot {config.Game.Slots}; "
                + $"per ip {filter.PacketsPerSecondPerIp} paket, {filter.KilobytesPerSecondPerIp} KB, {filter.ConnectionsPerIp} koneksi"
            : "tanpa filter udp";
    }

    private void Save(Func<GuardState, GuardState> change)
    {
        if (_state.Change(change) is { } problem)
            _logger.LogWarning("Keadaan tidak bisa disimpan: {Problem}", problem);
    }
}
