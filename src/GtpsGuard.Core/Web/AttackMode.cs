using GtpsGuard.Configuration;
using GtpsGuard.Monitoring;
using GtpsGuard.Protection;

namespace GtpsGuard.Web;

public enum AttackSetting
{
    Auto,
    On,
    Off
}

public sealed class AttackMode(Func<GuardConfig> readConfig, StateStore state)
{
    private readonly AttackDetector _detector = new();
    private volatile bool _isDetected;

    // pilihan lewat perintah berlaku sampai isi config-nya diganti
    public AttackSetting Setting
    {
        get
        {
            var configured = readConfig().Web.UnderAttack.Mode;
            return state.Current is { ChosenAttack: { } chosen } current && current.ConfigAttackThen == configured ? chosen : configured;
        }
    }

    public bool IsDetected => _isDetected;

    public bool IsActive => Setting switch
    {
        AttackSetting.On => true,
        AttackSetting.Off => false,
        _ => IsDetected
    };

    public ConfigProblem? Choose(AttackSetting setting) => state.Change(current => current with
    {
        ChosenAttack = setting,
        ConfigAttackThen = readConfig().Web.UnderAttack.Mode
    });

    public AttackEvent? Observe(double requestsPerSecond, TimeSpan elapsed)
    {
        // config-nya sudah diganti, jangan sampai pilihan lama hidup lagi pas diganti balik
        if (state.Current is { ChosenAttack: not null } current && current.ConfigAttackThen != readConfig().Web.UnderAttack.Mode)
            state.Change(before => before with { ChosenAttack = null });

        var attackEvent = _detector.Observe(requestsPerSecond, elapsed, readConfig().AttackDetection.Web.Limits);
        _isDetected = _detector.IsUnderAttack;
        return attackEvent;
    }
}
