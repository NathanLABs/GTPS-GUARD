using GtpsGuard.Configuration;
using GtpsGuard.Monitoring;
using GtpsGuard.Protection;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;

namespace GtpsGuard.Tests.Web;

public sealed class AttackModeTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private GuardConfig _config = new()
    {
        AttackDetection = new AttackDetectionConfig
        {
            Web = new WebAttackConfig { RequestsPerSecond = 100, StartAfterSeconds = 5, StopAfterSeconds = 60 }
        }
    };

    private AttackMode _attack;

    public AttackModeTests() => _attack = Start();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Turns_on_during_an_attack_and_off_after_it_has_been_quiet_for_a_while()
    {
        Assert.Null(Observe(500, seconds: 4));
        Assert.False(_attack.IsActive);

        Assert.IsType<AttackEvent.Started>(Observe(500, seconds: 1));
        Assert.True(_attack.IsActive);

        Assert.Null(Observe(10, seconds: 59));
        Assert.True(_attack.IsActive);
        Assert.IsType<AttackEvent.Ended>(Observe(10, seconds: 1));
        Assert.False(_attack.IsActive);
    }

    [Fact]
    public void Owner_can_decide_himself()
    {
        _attack.Choose(AttackSetting.On);
        Assert.True(_attack.IsActive);

        _attack.Choose(AttackSetting.Off);
        Observe(500, seconds: 10);
        Assert.False(_attack.IsActive);

        _attack.Choose(AttackSetting.Auto);
        Assert.True(_attack.IsActive);
    }

    [Fact]
    public void Choice_survives_a_restart_until_the_config_says_something_else()
    {
        _attack.Choose(AttackSetting.On);
        Assert.Equal(AttackSetting.On, Start().Setting);

        Configure(AttackSetting.Off);
        Assert.Equal(AttackSetting.Off, _attack.Setting);
        Assert.Equal(AttackSetting.Off, Start().Setting);
    }

    [Fact]
    public void Old_choice_does_not_come_back_when_the_config_is_set_back()
    {
        _attack.Choose(AttackSetting.On);
        Configure(AttackSetting.Off);
        Observe(10, seconds: 1);

        Configure(AttackSetting.Auto);

        Assert.Equal(AttackSetting.Auto, _attack.Setting);
        Assert.Equal(AttackSetting.Auto, Start().Setting);
    }

    private void Configure(AttackSetting mode) =>
        _config = _config with { Web = _config.Web with { UnderAttack = new UnderAttackConfig { Mode = mode } } };

    private AttackMode Start() => new(() => _config, StateStore.Open(_folder.PathOf("state.json"), out _));

    private AttackEvent? Observe(double requestsPerSecond, int seconds)
    {
        AttackEvent? last = null;
        for (var i = 0; i < seconds; i++)
            last = _attack.Observe(requestsPerSecond, TimeSpan.FromSeconds(1)) ?? last;
        return last;
    }
}
