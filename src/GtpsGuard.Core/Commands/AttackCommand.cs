using GtpsGuard.Configuration;
using GtpsGuard.Web;

namespace GtpsGuard.Commands;

public sealed class AttackCommand(AttackMode attack, Func<GuardConfig> readConfig, Func<GuardMode> readMode) : IGuardCommand
{
    public string Name => "attack";

    public string Arguments => "[on|off|auto]";

    public string Description => "mengatur Under Attack Mode untuk halaman web";

    public string Execute(IReadOnlyList<string> arguments) => arguments.Select(a => a.ToLowerInvariant()).ToArray() switch
    {
        [] => $"Under Attack Mode {StatusText.Attack(attack.Setting, attack.IsDetected)}.{Note()}",
        ["on"] => Choose(AttackSetting.On, "Under Attack Mode menyala. Pengunjung web harus mengerjakan puzzle dulu, login game tidak."),
        ["off"] => Choose(AttackSetting.Off, "Under Attack Mode mati, dan tidak akan menyala sendiri."),
        ["auto"] => Choose(AttackSetting.Auto, "Under Attack Mode menyala sendiri saat web diserang, dan mati setelah tenang."),
        _ => "Tulis attack on, attack off, atau attack auto."
    };

    private string Choose(AttackSetting setting, string answer)
    {
        var problem = attack.Choose(setting);
        return answer + (problem is null ? "" : $" Tapi pilihan ini hilang setelah restart, karena {problem}.") + Note();
    }

    private string Note()
    {
        if (!readConfig().Web.Enabled)
            return " Ini baru ada gunanya setelah proxy web dinyalakan (web.enabled).";

        return readMode() == GuardMode.Protect || attack.Setting == AttackSetting.Off
            ? ""
            : " Ini baru berlaku setelah mode protect menyala.";
    }
}
