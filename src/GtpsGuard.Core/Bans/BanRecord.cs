using GtpsGuard.Net;

namespace GtpsGuard.Bans;

// bentuk ban yang bisa dikirim ke server lain, jamnya jam dunia
public sealed record BanRecord(
    AddressRange Target, DateTimeOffset ChangedAt, DateTimeOffset EndsAt, int Step, string Reason, bool IsWebOnly, bool IsLifted);
