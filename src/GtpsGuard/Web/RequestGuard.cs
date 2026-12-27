using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Protection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace GtpsGuard.Web;

internal sealed class RequestGuard(
    WebProxyHost host, AccessRules access, Func<GuardConfig> readConfig, Func<bool> isProtecting,
    Func<ClientAddress, bool> isRegular, WebOffenders offenders, RequestForwarder forwarder, TimeProvider time)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    public async Task HandleAsync(HttpContext context)
    {
        host.Counters.NoteRequest();
        try
        {
            await FindVisitorAsync(context, context.Features.Get<WebConnection>()!);
        }
        catch (Exception error) when (!context.RequestAborted.IsCancellationRequested)
        {
            host.Counters.LastError = error;
            await RefuseAsync(context, StatusCodes.Status500InternalServerError, "Ada masalah di server. Coba lagi sebentar.");
        }
    }

    private async Task FindVisitorAsync(HttpContext context, WebConnection connection)
    {
        var web = readConfig().Web;
        if (connection.Visitor is { } visitor)
        {
            await HandleAsync(context, web, connection.Peer, visitor);
            return;
        }

        // lewat proxy tepercaya, satu koneksi isinya bisa banyak orang
        var address = ForwardedFor.FindVisitor(context.Request.Headers["X-Forwarded-For"].ToArray(), web.TrustedProxies)
            ?? connection.Peer;
        visitor = host.Visitors.Hold(address);
        try
        {
            await HandleAsync(context, web, address, visitor);
        }
        finally
        {
            host.Visitors.Release(visitor);
        }
    }

    private async Task HandleAsync(HttpContext context, WebConfig web, ClientAddress address, Visitor visitor)
    {
        var request = context.Request;
        if (request.Method is "CONNECT" or "TRACE" || !request.Path.HasValue)
        {
            await RefuseAsync(context, StatusCodes.Status405MethodNotAllowed, "Tidak didukung.");
            return;
        }

        var kind = web.LoginPaths.Contains(request.Path.Value) ? RequestKind.Login
            : web.AssetPaths.Contains(request.Path.Value) ? RequestKind.Asset
            : RequestKind.Page;
        var lists = access.Current;
        var isAllowed = lists.Allowed.Contains(address);
        var isEnforcing = isProtecting() && !isAllowed;
        var now = time.GetTimestamp();

        if (!isAllowed && lists.BlockedFromWeb.Contains(address))
        {
            host.Counters.NoteRefusal(WebVerdict.Banned);
            if (isEnforcing)
            {
                context.Response.Headers.Connection = "close";
                await RefuseAsync(context, StatusCodes.Status403Forbidden, "Alamat Anda sedang diblokir.");
                return;
            }
        }
        else if (!isAllowed && !visitor.TryRequest(kind, web.Limits, now))
        {
            host.Counters.NoteRefusal(WebVerdict.RequestsTooFast);
            if (isEnforcing)
            {
                offenders.Note(address, visitor, "kebanyakan request web", now);
                await RefuseAsync(context, StatusCodes.Status429TooManyRequests, "Terlalu banyak permintaan. Coba lagi sebentar.");
                return;
            }
        }

        // tempat koneksi mulai habis, jadi jangan ditahan setelah dijawab
        if (host.Visitors.OpenConnections > web.Limits.Connections * 3 / 4)
            context.Response.Headers.Connection = "close";

        if (!await TryReceiveBodyAsync(context))
            return;

        if (isEnforcing)
            await ForwardInTurnAsync(context, web, address, visitor, kind);
        else
            await forwarder.SendAsync(context, web, address, kind);
    }

    private async Task ForwardInTurnAsync(
        HttpContext context, WebConfig web, ClientAddress address, Visitor visitor, RequestKind kind)
    {
        var places = web.Limits.UpstreamRequests;
        if (!visitor.TryStart(Math.Max(4, places / 4)))
        {
            host.Counters.NoteRefusal(WebVerdict.ServerBusy);
            await RefuseAsync(context, StatusCodes.Status503ServiceUnavailable, "Server sedang ramai. Coba lagi sebentar.");
            return;
        }

        try
        {
            if (!await host.Gate.EnterAsync(isRegular(address), places, Patience, context.RequestAborted))
            {
                host.Counters.NoteRefusal(WebVerdict.ServerBusy);
                await RefuseAsync(context, StatusCodes.Status503ServiceUnavailable, "Server sedang ramai. Coba lagi sebentar.");
                return;
            }

            try
            {
                await forwarder.SendAsync(context, web, address, kind);
            }
            finally
            {
                host.Gate.Leave(places);
            }
        }
        finally
        {
            visitor.Finish();
        }
    }

    // ditampung dulu di sini, biar pengirim yang lambat gak nahan web server game
    private static async Task<bool> TryReceiveBodyAsync(HttpContext context)
    {
        const int most = 64 * 1024;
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
}
