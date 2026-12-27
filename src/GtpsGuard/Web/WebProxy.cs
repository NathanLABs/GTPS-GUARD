using System.Net;
using System.Net.Sockets;
using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Protection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Forwarder;

namespace GtpsGuard.Web;

internal sealed record WebProxyParts(
    WebProxyHost Host, AccessRules Access, Func<GuardConfig> ReadConfig, Func<bool> IsProtecting,
    Func<ClientAddress, bool> IsRegular, WebOffenders Offenders, TimeProvider Time, ILoggerFactory Loggers);

internal sealed class WebProxy : IAsyncDisposable
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SlownessGrace = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);

    private readonly WebApplication _app;
    private readonly Upstream _upstream;

    private WebProxy(WebApplication app, Upstream upstream)
    {
        _app = app;
        _upstream = upstream;
    }

    public static async Task<WebProxy> StartAsync(WebConfig web, WebProxyParts parts, CancellationToken cancellation)
    {
        var connections = new ConnectionGuard(
            parts.Host, parts.Access, parts.ReadConfig, parts.IsProtecting, parts.IsRegular, parts.Offenders, parts.Time);

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.Services
            .AddSingleton(parts.Loggers)
            .AddSingleton<IHostLifetime, NoLifetime>()
            .Configure<HostOptions>(options => options.ShutdownTimeout = ShutdownTimeout)
            .Configure<SocketTransportOptions>(options => options.CreateBoundListenSocket = Bind)
            .AddHttpForwarder();
        builder.WebHost.UseKestrelCore().UseKestrelHttpsConfiguration().ConfigureKestrel(kestrel =>
        {
            SetLimits(kestrel, web);
            foreach (var port in web.HttpPorts)
                Listen(kestrel, web, port, listen => listen.Use(next => connection => connections.HandleAsync(connection, next)));

            foreach (var port in web.HttpsPorts)
            {
                Listen(kestrel, web, port, listen =>
                {
                    listen.Use(next => connection => connections.HandleAsync(connection, next));
                    listen.UseHttps(new TlsHandshakeCallbackOptions
                    {
                        HandshakeTimeout = HandshakeTimeout,
                        OnConnection = hello => ValueTask.FromResult(parts.Host.Certificates!.Find(hello.ClientHelloInfo.ServerName))
                    });
                });
            }
        });

        var app = builder.Build();
        var upstream = new Upstream(web);
        var requests = new RequestGuard(
            parts.Host, parts.Access, parts.ReadConfig, parts.IsProtecting, parts.IsRegular, parts.Offenders,
            new RequestForwarder(app.Services.GetRequiredService<IHttpForwarder>(), upstream, parts.Host), parts.Time);
        app.Run(requests.HandleAsync);

        var proxy = new WebProxy(app, upstream);
        try
        {
            await app.StartAsync(cancellation);
            return proxy;
        }
        catch
        {
            await proxy.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _upstream.Dispose();
    }

    private static void SetLimits(KestrelServerOptions kestrel, WebConfig web)
    {
        var slowest = web.Timeouts.SlowestBytesPerSecond;
        kestrel.AddServerHeader = false;
        kestrel.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(web.Timeouts.HeadersSeconds);
        kestrel.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(web.Timeouts.IdleSeconds);
        kestrel.Limits.MinRequestBodyDataRate = new MinDataRate(slowest, SlownessGrace);
        kestrel.Limits.MinResponseDataRate = new MinDataRate(slowest, SlownessGrace);
        kestrel.Limits.MaxRequestBodySize = web.Limits.BodyKilobytes * 1024L;

        // bawaannya 1 MB per koneksi, dikali ribuan koneksi RAM-nya habis
        kestrel.Limits.MaxRequestBufferSize = 32 * 1024;
        kestrel.Limits.MaxRequestHeadersTotalSize = 32 * 1024;
        kestrel.Limits.MaxRequestLineSize = 8 * 1024;
        kestrel.Limits.MaxRequestHeaderCount = 100;

        // jatah per IP sudah dihitung sendiri, ini cuma pagar terakhir
        kestrel.Limits.MaxConcurrentConnections = web.Limits.Connections * 2L;
    }

    private static void Listen(KestrelServerOptions kestrel, WebConfig web, int port, Action<ListenOptions> configure)
    {
        void Configure(ListenOptions listen)
        {
            listen.Protocols = HttpProtocols.Http1;
            configure(listen);
        }

        if (web.ListenAddress is { } address)
            kestrel.Listen(address, port, Configure);
        else
            kestrel.ListenAnyIP(port, Configure);
    }

    // eksklusif, biar program lain gak bisa ikut nebeng di port yang sama
    private static Socket Bind(EndPoint endpoint)
    {
        var address = (IPEndPoint)endpoint;
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        try
        {
            if (address.Address.Equals(IPAddress.IPv6Any))
                socket.DualMode = true;
            socket.Bind(address);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    // Ctrl+C dan penutupan jendela sudah diurus aplikasi utamanya
    private sealed class NoLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
