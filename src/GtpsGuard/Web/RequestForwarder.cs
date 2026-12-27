using System.Net;
using System.Net.Http;
using GtpsGuard.Configuration;
using GtpsGuard.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Yarp.ReverseProxy.Forwarder;

namespace GtpsGuard.Web;

internal sealed class RequestForwarder(IHttpForwarder forwarder, Upstream upstream, WebProxyHost host)
{
    public async Task SendAsync(HttpContext context, WebConfig web, ClientAddress visitor, RequestKind kind)
    {
        var method = context.Request.Method;
        var isTrusted = context.Features.Get<WebConnection>() is { Visitor: null };
        var request = new ForwarderRequestConfig
        {
            ActivityTimeout = TimeSpan.FromSeconds(web.Timeouts.UpstreamSeconds),
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact
        };

        var error = await forwarder.SendAsync(
            context, upstream.PrefixFor(visitor), upstream.InvokerFor(method), request,
            new HeaderTransformer(upstream, visitor, isTrusted), context.RequestAborted);

        if (error == ForwarderError.None)
        {
            if (kind == RequestKind.Login && context.Response.StatusCode is 403 or 429)
                host.Counters.NoteLoginRefusal();
            return;
        }

        if (context.RequestAborted.IsCancellationRequested)
            return;

        host.Counters.NoteUpstreamFailure(context.Features.Get<IForwarderErrorFeature>()?.Exception);
        await RequestGuard.RefuseAsync(context, context.Response.StatusCode, "Server game sedang tidak bisa dihubungi. Coba lagi sebentar.");
    }

    private sealed class HeaderTransformer(Upstream upstream, ClientAddress visitor, bool isTrusted) : HttpTransformer
    {
        private const string ForwardedProto = "X-Forwarded-Proto";

        // semua yang sering dipakai buat ngaku-ngaku IP lain
        private static readonly HashSet<string> AddressHeaders = new(StringComparer.OrdinalIgnoreCase)
        {
            "Forwarded", "X-Forwarded-For", "X-Forwarded-Host", ForwardedProto, "X-Forwarded-Port", "X-Forwarded-Prefix",
            "X-Forwarded-Server", "X-Forwarded-Ssl", "X-Forwarded-Scheme", "X-Original-Forwarded-For", "X-Real-IP", "X-Client-IP",
            "X-Cluster-Client-IP", "X-Remote-IP", "X-Remote-Addr", "X-Originating-IP", "X-ProxyUser-IP", "X-Host", "Client-IP",
            "True-Client-IP", "Fastly-Client-IP", "CF-Connecting-IP", "CF-Connecting-IPv6", "CF-Pseudo-IPv4"
        };

        public override async ValueTask TransformRequestAsync(
            HttpContext context, HttpRequestMessage request, string destinationPrefix, CancellationToken cancellation)
        {
            await base.TransformRequestAsync(context, request, destinationPrefix, cancellation);
            request.RequestUri = MakeAddress(context, destinationPrefix);

            // X_Forwarded_For juga dibaca sama sebagian program
            foreach (var name in context.Request.Headers.Keys)
            {
                if (AddressHeaders.Contains(name.Replace('_', '-')))
                    request.Headers.Remove(name);
            }

            var isSecure = isTrusted && context.Request.Headers[ForwardedProto].ToString() is "http" or "https"
                ? context.Request.Headers[ForwardedProto].ToString() == "https"
                : context.Request.IsHttps;
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", visitor.ToString());
            request.Headers.TryAddWithoutValidation(ForwardedProto, isSecure ? "https" : "http");

            // isinya sudah lengkap di sini, gak usah nunggu izin 100-continue
            request.Headers.ExpectContinue = null;
            request.Headers.ConnectionClose = Upstream.MayReuse(context.Request.Method) ? null : true;
        }

        public override ValueTask<bool> TransformResponseAsync(
            HttpContext context, HttpResponseMessage? answer, CancellationToken cancellation)
        {
            if (answer is not null && Upstream.MayReuse(context.Request.Method))
                upstream.NoteAnswer(answer);
            return base.TransformResponseAsync(context, answer, cancellation);
        }

        // alamatnya diterusin persis kayak yang dikirim, jangan sampai %7C berubah jadi |
        private static Uri MakeAddress(HttpContext context, string destinationPrefix)
        {
            var target = context.Features.Get<IHttpRequestFeature>()!.RawTarget;
            return target.StartsWith('/')
                ? new Uri(destinationPrefix + target, new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true })
                : RequestUtilities.MakeDestinationAddress(destinationPrefix, context.Request.Path, context.Request.QueryString);
        }
    }
}
