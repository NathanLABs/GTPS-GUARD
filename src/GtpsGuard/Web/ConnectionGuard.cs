using System.Net;
using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Protection;
using Microsoft.AspNetCore.Connections;

namespace GtpsGuard.Web;

// jalan sebelum TLS, jadi yang ditolak belum sempat ngabisin CPU
internal sealed class ConnectionGuard(
    WebProxyHost host, AccessRules access, Func<GuardConfig> readConfig, Func<bool> isProtecting,
    Func<ClientAddress, bool> isRegular, WebOffenders offenders, TimeProvider time)
{
    public async Task HandleAsync(ConnectionContext connection, ConnectionDelegate next)
    {
        if (connection.RemoteEndPoint is not IPEndPoint remote)
        {
            await next(connection);
            return;
        }

        var peer = ClientAddress.From(remote.Address);
        var web = readConfig().Web;
        if (web.TrustedProxies.Contains(peer))
        {
            connection.Features.Set(new WebConnection(peer, null));
            await next(connection);
            return;
        }

        var visitor = host.Visitors.Hold(peer);
        try
        {
            if (!TryOpen(peer, visitor, web.Limits))
            {
                connection.Abort(new ConnectionAbortedException("Ditolak GTPS-GUARD"));
                return;
            }

            try
            {
                connection.Features.Set(new WebConnection(peer, visitor));
                await next(connection);
            }
            finally
            {
                host.Visitors.Close(visitor);
            }
        }
        finally
        {
            host.Visitors.Release(visitor);
        }
    }

    private bool TryOpen(ClientAddress peer, Visitor visitor, WebLimitsConfig limits)
    {
        var lists = access.Current;
        var isAllowed = lists.Allowed.Contains(peer);
        var isEnforcing = isProtecting() && !isAllowed;
        var isBanned = lists.BlockedFromWeb.Contains(peer);
        if (isBanned)
        {
            host.Counters.NoteRefusal(WebVerdict.Banned);
            if (isEnforcing)
                return false;
        }

        var now = time.GetTimestamp();
        var verdict = host.Visitors.Open(visitor, limits, isAllowed || isRegular(peer), isEnforcing, now);
        if (verdict == WebVerdict.Passed || isAllowed || isBanned)
            return true;

        host.Counters.NoteRefusal(verdict);
        if (!isEnforcing)
            return true;

        // tempatnya habis itu bukan salah dia
        if (verdict != WebVerdict.ServerFull)
            offenders.Note(peer, visitor, "kebanyakan koneksi web", now);
        return false;
    }
}
