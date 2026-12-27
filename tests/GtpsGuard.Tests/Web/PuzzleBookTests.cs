using System.Security.Cryptography;
using System.Text;
using GtpsGuard.Net;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Web;

public class PuzzleBookTests
{
    private const string Browser = "Mozilla/5.0 (Windows NT 10.0)";

    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    private static readonly ClientAddress Visitor = Addresses.One("203.0.113.7");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 27, 8, 0, 0, TimeSpan.Zero));
    private readonly PuzzleBook _book;

    public PuzzleBookTests() => _book = new PuzzleBook(Key, _time);

    [Fact]
    public void Solved_puzzle_is_accepted_and_the_pass_lasts_as_long_as_promised()
    {
        Assert.Equal(PuzzleResult.Solved, Check(Solve(NewPuzzle())));

        var pass = _book.CreatePass(Visitor, Browser, TimeSpan.FromMinutes(60));
        Assert.True(_book.IsPass(pass, Visitor, Browser));
        _time.Advance(TimeSpan.FromMinutes(60) - TimeSpan.FromSeconds(1));
        Assert.True(_book.IsPass(pass, Visitor, Browser));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(_book.IsPass(pass, Visitor, Browser));
    }

    [Fact]
    public void Answer_that_was_not_worked_out_is_wrong()
    {
        var puzzle = NewPuzzle(difficulty: 12);
        var wrong = Enumerable.Range(0, 50).Select(i => $"{puzzle}.{i}").First(a => ZeroBits(a) < 12);

        Assert.Equal(PuzzleResult.Wrong, Check(wrong));
    }

    [Fact]
    public void Puzzle_and_pass_belong_to_one_address_and_one_browser()
    {
        var answer = Solve(NewPuzzle());
        var pass = _book.CreatePass(Visitor, Browser, TimeSpan.FromHours(1));

        Assert.Equal(PuzzleResult.Forged, _book.Check(answer, Addresses.One("203.0.113.8"), Browser));
        Assert.Equal(PuzzleResult.Forged, _book.Check(answer, Visitor, "curl/8"));
        Assert.False(_book.IsPass(pass, Addresses.One("203.0.113.8"), Browser));
        Assert.False(_book.IsPass(pass, Visitor, "curl/8"));
    }

    [Fact]
    public void Ipv6_visitor_may_change_the_last_half_of_the_address()
    {
        var pass = _book.CreatePass(Addresses.One("2001:db8::1"), Browser, TimeSpan.FromHours(1));

        Assert.True(_book.IsPass(pass, Addresses.One("2001:db8::ffff"), Browser));
        Assert.False(_book.IsPass(pass, Addresses.One("2001:db8:0:1::1"), Browser));
    }

    [Fact]
    public void Old_puzzle_is_no_longer_accepted()
    {
        var answer = Solve(NewPuzzle());

        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(PuzzleResult.Expired, Check(answer));
    }

    [Fact]
    public void Making_the_puzzle_easier_or_longer_valid_breaks_the_signature()
    {
        var parts = NewPuzzle(difficulty: 20).Split('.');
        var easier = string.Join('.', parts[0], "1", parts[2], parts[3]);
        var longer = string.Join('.', long.Parse(parts[0]) + 1, parts[1], parts[2], parts[3]);

        Assert.Equal(PuzzleResult.Forged, Check(Solve(easier)));
        Assert.Equal(PuzzleResult.Forged, Check($"{longer}.1"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("1.2.3.4.5")]
    [InlineData("....")]
    [InlineData("-1.10.aa.bb.1")]
    [InlineData("99999999999999999999.10.aa.bb.1")]
    public void Nonsense_is_never_an_answer_or_a_pass(string text)
    {
        Assert.NotEqual(PuzzleResult.Solved, Check(text));
        Assert.False(_book.IsPass(text, Visitor, Browser));
        Assert.NotEqual(PuzzleResult.Solved, Check($"{NewPuzzle()}.{text}"));
    }

    [Fact]
    public void Pass_of_another_installation_is_worthless()
    {
        var other = new PuzzleBook(RandomNumberGenerator.GetBytes(32), _time);

        Assert.False(_book.IsPass(other.CreatePass(Visitor, Browser, TimeSpan.FromHours(1)), Visitor, Browser));
    }

    [Fact]
    public void Puzzle_cannot_be_used_as_a_pass()
    {
        var puzzle = NewPuzzle().Split('.');

        Assert.False(_book.IsPass($"{puzzle[0]}.{puzzle[3]}", Visitor, Browser));
    }

    [Fact]
    public void Answer_fits_in_one_block_of_the_hash_so_phones_can_keep_up()
    {
        Assert.InRange($"{NewPuzzle().Split('.')[3]}.{int.MaxValue}".Length, 1, 55);
    }

    private string NewPuzzle(int difficulty = 8) => _book.CreatePuzzle(Visitor, Browser, difficulty);

    private PuzzleResult Check(string answer) => _book.Check(answer, Visitor, Browser);

    // sama kayak yang dikerjain browser
    private static string Solve(string puzzle)
    {
        var difficulty = int.Parse(puzzle.Split('.')[1]);
        return Enumerable.Range(0, int.MaxValue).Select(i => $"{puzzle}.{i}").First(answer => ZeroBits(answer) >= difficulty);
    }

    private static int ZeroBits(string answer)
    {
        var parts = answer.Split('.');
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes($"{parts[3]}.{parts[4]}"));
        return hash.TakeWhile(b => b == 0).Count() * 8 + int.LeadingZeroCount(hash.First(b => b != 0)) - 24;
    }
}
