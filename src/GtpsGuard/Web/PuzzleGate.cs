using GtpsGuard.Configuration;
using GtpsGuard.Net;
using Microsoft.AspNetCore.Http;

namespace GtpsGuard.Web;

internal sealed class PuzzleGate(
    Lazy<PuzzleBook> book, UnderAttackPage page, PuzzleLog log, WebProxyHost host, WebOffenders offenders, TimeProvider time)
{
    public const string CookiePrefix = "gtpsguard_";

    private const string PuzzleCookie = CookiePrefix + "soal";
    private const string AnswerCookie = CookiePrefix + "jawaban";
    private const string PassCookie = CookiePrefix + "lolos";

    // true = boleh lanjut
    public async Task<bool> TryPassAsync(
        HttpContext context, WebConfig web, ClientAddress address, Visitor visitor, bool isSecure, bool isEnforcing)
    {
        var userAgent = context.Request.Headers.UserAgent.ToString();
        var cookies = context.Request.Cookies;
        if (cookies[PassCookie] is { } pass && book.Value.IsPass(pass, address, userAgent))
            return true;

        var path = context.Request.Path.Value!;
        if (cookies[AnswerCookie] is { } answer)
        {
            var result = book.Value.Check(answer, address, userAgent);
            context.Response.Cookies.Delete(AnswerCookie);
            if (result == PuzzleResult.Solved)
            {
                Admit(context, web, address, visitor, userAgent, isSecure);
                log.Solved(address, path);
                return true;
            }

            log.Failed(address, Describe(result), path);
        }

        host.Counters.NoteRefusal(WebVerdict.NeedsPuzzle);
        if (!isEnforcing)
            return true;

        var now = time.GetTimestamp();
        if (!visitor.TryAskPuzzle(now))
        {
            log.Failed(address, "tidak-dijawab", path);
            offenders.Note(address, visitor, "tidak mengerjakan puzzle", now);
        }

        if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
            && context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Cookies.Append(
                PuzzleCookie, book.Value.CreatePuzzle(address, userAgent, web.UnderAttack.Difficulty),
                Options(PuzzleBook.TimeToSolve, isSecure, isHidden: false));
            await page.WriteAsync(context);
            return false;
        }

        await RequestGuard.RefuseAsync(context, StatusCodes.Status403Forbidden, "Server sedang diserang. Buka lewat browser dulu, lalu coba lagi.");
        return false;
    }

    private static string Describe(PuzzleResult result) => result switch
    {
        PuzzleResult.Expired => "kedaluwarsa",
        PuzzleResult.Forged => "bukan-miliknya",
        PuzzleResult.Wrong => "salah",
        _ => "ngawur"
    };

    private static CookieOptions Options(TimeSpan length, bool isSecure, bool isHidden) => new()
    {
        Path = "/",
        MaxAge = length,
        SameSite = SameSiteMode.Lax,
        Secure = isSecure,
        HttpOnly = isHidden,
        IsEssential = true
    };

    private void Admit(
        HttpContext context, WebConfig web, ClientAddress address, Visitor visitor, string userAgent, bool isSecure)
    {
        var length = TimeSpan.FromMinutes(web.UnderAttack.PassMinutes);
        context.Response.Cookies.Append(PassCookie, book.Value.CreatePass(address, userAgent, length), Options(length, isSecure, isHidden: true));
        context.Response.Cookies.Delete(PuzzleCookie);
        visitor.NoteSolved();
        host.Counters.NoteSolved();
    }
}
