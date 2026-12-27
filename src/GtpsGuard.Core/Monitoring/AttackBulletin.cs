namespace GtpsGuard.Monitoring;

public enum AttackTarget
{
    Game,
    Web
}

public sealed record AttackNotice(AttackTarget Target, AttackEvent Event, double Limit);

// satu tempat buat yang mau tahu kalau ada serangan
public sealed class AttackBulletin
{
    public event Action<AttackNotice>? Published;

    public void Publish(AttackNotice notice) => Published?.Invoke(notice);
}
