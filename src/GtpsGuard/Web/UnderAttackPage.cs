using System.IO.Compression;
using Microsoft.AspNetCore.Http;

namespace GtpsGuard.Web;

// halamannya sama buat semua orang, jadi cukup dikompres sekali. soalnya dititip di cookie
internal sealed class UnderAttackPage
{
    private readonly byte[] _plain;
    private readonly byte[] _brotli;
    private readonly byte[] _gzip;

    public UnderAttackPage()
    {
        using var resource = typeof(UnderAttackPage).Assembly.GetManifestResourceStream("under-attack.html")!;
        using var copy = new MemoryStream();
        resource.CopyTo(copy);
        _plain = copy.ToArray();
        _brotli = Compress(output => new BrotliStream(output, CompressionLevel.SmallestSize));
        _gzip = Compress(output => new GZipStream(output, CompressionLevel.SmallestSize));
    }

    public async Task WriteAsync(HttpContext context)
    {
        var accepted = context.Request.Headers.AcceptEncoding.ToString();
        var (body, encoding) = accepted.Contains("br", StringComparison.OrdinalIgnoreCase) ? (_brotli, "br")
            : accepted.Contains("gzip", StringComparison.OrdinalIgnoreCase) ? (_gzip, "gzip")
            : (_plain, "");

        var response = context.Response;
        response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength = body.Length;
        response.Headers.CacheControl = "no-store";
        response.Headers.Vary = "Accept-Encoding, Cookie";
        response.Headers.ContentSecurityPolicy =
            "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; worker-src blob:; frame-ancestors 'none'";
        if (encoding.Length > 0)
            response.Headers.ContentEncoding = encoding;
        if (!HttpMethods.IsHead(context.Request.Method))
            await response.Body.WriteAsync(body, context.RequestAborted);
    }

    private byte[] Compress(Func<Stream, Stream> open)
    {
        using var output = new MemoryStream();
        using (var compressor = open(output))
            compressor.Write(_plain);
        return output.ToArray();
    }
}
