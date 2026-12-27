using GtpsGuard.Configuration;
using GtpsGuard.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace GtpsGuard.Web;

internal sealed class RequestGuard(WebProxyParts parts, RequestForwarder forwarder)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly WebProxyHost _host = parts.Host;

    public async Task HandleAsync(HttpContext context)
    {
        try
        {
            await FindVisitorAsync(context, context.Features.Get<WebConnection>()!);
        }
        catch (Exception error) when (!context.RequestAborted.IsCancellationRequested)
        {
            _host.Counters.LastError = error;
            await RefuseAsync(context, StatusCodes.Status500InternalServerError, "Ada masalah di server. Coba lagi sebentar.");
        }
    }

    internal static Task RefuseAsync(HttpContext context, int status, string message)
    {
        if (context.Response.HasStarted)
            return Task.CompletedTask;

        context.Response.StatusCode = status;
        context.Response.ContentType = "text/plain; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        if (status is StatusCodes.Status429TooManyRequests or StatusCodes.Status503ServiceUnavailable)
            context.Response.Headers.RetryAfter = "5";
        return context.Response.WriteAsync(message, CancellationToken.None);
    }

    private async Task FindVisitorAsync(HttpContext context, WebConnection connection)
    {
        var web = parts.ReadConfig().Web;
        if (connection.Visitor is { } visitor)
        {
            await HandleAsync(new Visit(context, web, connection.Peer, visitor, context.Request.IsHttps));
            return;
        }

        // lewat proxy tepercaya, satu koneksi isinya bisa banyak orang
        var headers = context.Request.Headers;
        var address = ForwardedFor.FindVisitor(headers["X-Forwarded-For"].ToArray(), web.TrustedProxies) ?? connection.Peer;
        visitor = _host.Visitors.Hold(address);
        try
        {
            var isSecure = headers["X-Forwarded-Proto"].ToString() is "http" or "https"
                ? headers["X-Forwarded-Proto"] == "https"
                : context.Request.IsHttps;
            await HandleAsync(new Visit(context, web, address, visitor, isSecure));
        }
        finally
        {
            _host.Visitors.Release(visitor);
        }
    }

    private async Task HandleAsync(Visit visit)
    {
        var (context, web, address, visitor, _) = visit;
        var kind = visit.Kind;
        _host.Counters.NoteRequest(kind);
        var lists = parts.Access.Current;
        var isAllowed = lists.Allowed.Contains(address);
        var isEnforcing = parts.IsProtecting() && !isAllowed;
        if (!isAllowed && await TryRefuseAsync(visit, kind, lists.BlockedFromWeb.Contains(address), isEnforcing))
            return;

        // sesudah dihitung, biar yang ngebanjirin pakai ini tetap kena batas
        if (context.Request.Method is "CONNECT" or "TRACE" || !context.Request.Path.HasValue)
        {
            await RefuseAsync(context, StatusCodes.Status405MethodNotAllowed, "Tidak didukung.");
            return;
        }

        // kunci halaman tetap berlaku di mode monitor, ini bukan urusan serangan
        if (web.ProtectedAreas.FirstOrDefault(area => area.Path.Covers(context.Request.Path.Value!)) is { } area
            && !await parts.Passwords.TryEnterAsync(context, area, address, visitor, visit.IsSecure))
            return;

        // tempat koneksi mulai habis, jadi jangan ditahan setelah dijawab
        if (_host.Visitors.OpenConnections > web.Limits.Connections * 3 / 4)
            context.Response.Headers.Connection = "close";

        HideOwnCookies(context.Request.Headers);
        if (!await TryReceiveBodyAsync(context))
            return;

        if (isEnforcing)
            await ForwardInTurnAsync(visit, kind);
        else
            await forwarder.SendAsync(context, web, address, kind, visit.IsSecure);
    }

    // true = sudah dijawab, jangan diterusin
    private async Task<bool> TryRefuseAsync(Visit visit, RequestKind kind, bool isBanned, bool isEnforcing)
    {
        var (context, web, address, visitor, isSecure) = visit;
        var now = parts.Time.GetTimestamp();
        var verdict = isBanned ? WebVerdict.Banned : Judge(visit, kind, now);
        if (verdict != WebVerdict.Passed)
        {
            _host.Counters.NoteRefusal(verdict);
            if (!isEnforcing)
                return false;

            if (verdict == WebVerdict.RequestsTooFast)
                parts.Offenders.Note(address, visitor, "kebanyakan request web", now);
            else if (verdict == WebVerdict.BadUserAgent)
                parts.Offenders.Note(address, visitor, "programnya diblokir tapi terus mencoba", now);
            else if (verdict == WebVerdict.Banned)
                context.Response.Headers.Connection = "close";

            var (status, message) = Explain(verdict);
            await RefuseAsync(context, status, message);
            return true;
        }

        // game gak bisa ngerjain puzzle, jadi alamat login dan file game gak pernah ditanya
        return kind == RequestKind.Page
            && parts.Attack.IsActive
            && !web.AllowedUserAgents.Contains(context.Request.Headers.UserAgent.ToString())
            && !await parts.Puzzles.TryPassAsync(context, web, address, visitor, isSecure, isEnforcing);
    }

    private static WebVerdict Judge(Visit visit, RequestKind kind, long now)
    {
        var (context, web, _, visitor, _) = visit;
        var headers = context.Request.Headers;
        var userAgent = headers.UserAgent.ToString();
        if (web.BlockedUserAgents.Contains(userAgent) && !web.AllowedUserAgents.Contains(userAgent))
            return WebVerdict.BadUserAgent;

        if (!visitor.TryRequest(kind, web.Limits, now))
            return WebVerdict.RequestsTooFast;

        return headers.Range.Count > 0 && !web.Range.IsAccepted(context.Request.Path.Value!, headers.Range.ToString())
            ? WebVerdict.BadRange
            : WebVerdict.Passed;
    }

    private static (int Status, string Message) Explain(WebVerdict verdict) => verdict switch
    {
        WebVerdict.Banned => (StatusCodes.Status403Forbidden, "Alamat Anda sedang diblokir."),
        WebVerdict.BadUserAgent => (StatusCodes.Status403Forbidden, "Program ini tidak diizinkan."),
        WebVerdict.BadRange => (StatusCodes.Status416RangeNotSatisfiable, "Potongan file seperti itu tidak dilayani."),
        _ => (StatusCodes.Status429TooManyRequests, "Terlalu banyak permintaan. Coba lagi sebentar.")
    };

    private async Task ForwardInTurnAsync(Visit visit, RequestKind kind)
    {
        var (context, web, address, visitor, isSecure) = visit;
        var places = web.Limits.UpstreamRequests;
        if (!await _host.Gate.EnterAsync(visitor, parts.IsRegular(address), places, Patience, context.RequestAborted))
        {
            _host.Counters.NoteRefusal(WebVerdict.ServerBusy);
            await RefuseAsync(context, StatusCodes.Status503ServiceUnavailable, "Server sedang ramai. Coba lagi sebentar.");
            return;
        }

        try
        {
            await forwarder.SendAsync(context, web, address, kind, isSecure);
        }
        finally
        {
            _host.Gate.Leave(visitor, places);
        }
    }

    // cookie buatan sendiri gak usah ikut sampai ke .exe gtps
    private static void HideOwnCookies(IHeaderDictionary headers)
    {
        var cookies = headers.Cookie.ToString();
        if (!cookies.Contains(PuzzleGate.CookiePrefix, StringComparison.Ordinal))
            return;

        var others = cookies.Split(';', StringSplitOptions.TrimEntries)
            .Where(cookie => !cookie.StartsWith(PuzzleGate.CookiePrefix, StringComparison.Ordinal)).ToList();
        if (others.Count > 0)
            headers.Cookie = string.Join("; ", others);
        else
            headers.Remove("Cookie");
    }

    // ditampung dulu di sini, biar pengirim yang lambat gak nahan web server game
    private static async Task<bool> TryReceiveBodyAsync(HttpContext context)
    {
        const int most = 32 * 1024;
        if (context.Features.Get<IHttpRequestBodyDetectionFeature>() is not { CanHaveBody: true })
            return true;

        try
        {
            var reader = context.Request.BodyReader;
            var wanted = (int)Math.Min(most, context.Request.ContentLength ?? most);
            var received = await reader.ReadAtLeastAsync(wanted, context.RequestAborted);
            reader.AdvanceTo(received.Buffer.Start, received.Buffer.End);
            return true;
        }
        catch (BadHttpRequestException error)
        {
            await RefuseAsync(context, error.StatusCode, "Permintaan tidak bisa dibaca.");
            return false;
        }
        catch (Exception error) when (error is IOException or OperationCanceledException)
        {
            return false;
        }
    }

    private sealed record Visit(HttpContext Context, WebConfig Web, ClientAddress Address, Visitor Visitor, bool IsSecure)
    {
        // /player/..%2ftoko itu bukan alamat login, cuma nyamar
        public RequestKind Kind => Context.Request.Path.Value is not { } path || path.AsSpan().ContainsAny('%', '\\') ? RequestKind.Page
            : Web.LoginPaths.Contains(path) ? RequestKind.Login
            : Web.AssetPaths.Contains(path) ? RequestKind.Asset
            : RequestKind.Page;
    }
}
