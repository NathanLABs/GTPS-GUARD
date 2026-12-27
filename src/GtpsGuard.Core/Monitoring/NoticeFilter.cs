namespace GtpsGuard.Monitoring;

// serangan yang hidup-mati bisa bikin puluhan pesan, jadi dikasih jeda
public sealed class NoticeFilter(TimeProvider time)
{
    private readonly Dictionary<AttackTarget, (long SentAt, bool IsAnnounced)> _last = [];

    public bool ShouldSend(AttackNotice notice, TimeSpan pause)
    {
        var hasLast = _last.TryGetValue(notice.Target, out var last);
        var isWanted = notice.Event is AttackEvent.Started
            ? !hasLast || time.GetElapsedTime(last.SentAt) >= pause
            : last.IsAnnounced;

        _last[notice.Target] = isWanted
            ? (time.GetTimestamp(), notice.Event is AttackEvent.Started)
            : (last.SentAt, false);
        return isWanted;
    }
}
