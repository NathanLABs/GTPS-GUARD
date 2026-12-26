using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Net;

namespace GtpsGuard.Protection;

public sealed record AccessLists(AddressSet Allowed, AddressSet Blocked);

// gabungan config, perintah whitelist, dan ban yang masih jalan
public sealed class AccessRules
{
    private readonly Func<GuardConfig> _readConfig;
    private readonly StateStore _state;
    private readonly BanList _bans;
    private readonly Lock _lock = new();

    private AccessLists _current = new(AddressSet.Empty, AddressSet.Empty);
    private (AccessConfig? Config, IReadOnlyList<AddressRange>? Whitelist, int Bans) _source;

    public AccessRules(Func<GuardConfig> readConfig, StateStore state, BanList bans)
    {
        _readConfig = readConfig;
        _state = state;
        _bans = bans;
        Refresh();
    }

    public AccessLists Current => Volatile.Read(ref _current);

    public void Refresh()
    {
        lock (_lock)
        {
            _bans.RemoveExpired();

            var source = (Config: _readConfig().Access, _state.Current.Whitelist, Bans: _bans.Version);
            if (ReferenceEquals(source.Config, _source.Config)
                && ReferenceEquals(source.Whitelist, _source.Whitelist)
                && source.Bans == _source.Bans)
                return;

            _source = source;
            var allowed = AddressSet.From([.. source.Config.Whitelist, .. source.Whitelist]);
            var blocked = AddressSet.From([.. source.Config.Blacklist, .. _bans.Active.Select(ban => ban.Target)]);
            Volatile.Write(ref _current, new AccessLists(allowed, blocked.Except(allowed)));
        }
    }
}
