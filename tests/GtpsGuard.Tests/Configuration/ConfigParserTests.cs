using GtpsGuard.Configuration;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.Configuration;

public class ConfigParserTests
{
    private static readonly HashSet<int> RdpPorts = [3389, 50123];

    [Fact]
    public void Empty_object_uses_safe_defaults()
    {
        var config = ParseValid("{}");

        Assert.Equal(GuardMode.Monitor, config.Mode);
        Assert.Equal([17091], config.Game.UdpPorts);
        Assert.Equal(LogLevel.Information, config.Logging.Level);
        Assert.Equal("logs", config.Logging.Directory);
    }

    [Fact]
    public void Every_setting_is_read_from_the_file()
    {
        var config = ParseValid("""
            {
              "mode": "monitor",
              "game": { "udpPorts": [17091, 17092] },
              "monitor": { "statusEverySeconds": 30, "summaryMinutes": 15 },
              "attackDetection": {
                "udp": { "packetsPerSecond": 9000, "startAfterSeconds": 3, "stopAfterSeconds": 90 }
              },
              "logging": {
                "directory": "D:/log-gtps", "level": "debug",
                "maxFileSizeMb": 5, "maxTotalSizeMb": 100, "retentionDays": 7
              }
            }
            """);

        Assert.Equal(GuardMode.Monitor, config.Mode);
        Assert.Equal([17091, 17092], config.Game.UdpPorts);
        Assert.Equal(30, config.Monitor.StatusEverySeconds);
        Assert.Equal(15, config.Monitor.SummaryMinutes);
        Assert.Equal(9000, config.AttackDetection.Udp.PacketsPerSecond);
        Assert.Equal(3, config.AttackDetection.Udp.StartAfterSeconds);
        Assert.Equal(90, config.AttackDetection.Udp.StopAfterSeconds);
        Assert.Equal("D:/log-gtps", config.Logging.Directory);
        Assert.Equal(LogLevel.Debug, config.Logging.Level);
        Assert.Equal(5, config.Logging.MaxFileSizeMb);
        Assert.Equal(100, config.Logging.MaxTotalSizeMb);
        Assert.Equal(7, config.Logging.RetentionDays);
    }

    [Fact]
    public void Comments_and_trailing_commas_are_allowed()
    {
        var config = ParseValid("""
            {
              // catatan pemilik server
              "monitor": { "summaryMinutes": 10, },
            }
            """);

        Assert.Equal(10, config.Monitor.SummaryMinutes);
    }

    [Fact]
    public void Protect_mode_is_refused_while_nothing_can_block_yet()
    {
        var problem = ParseSingleProblem("""{ "mode": "protect" }""");

        Assert.Equal("mode", problem.Location);
        Assert.Contains("belum tersedia", problem.Message);
    }

    [Fact]
    public void Misspelled_key_is_reported_with_the_closest_known_key()
    {
        var problem = ParseUnknownKey("""{ "attackDetection": { "udp": { "packetPerSecond": 9000 } } }""");

        Assert.Equal("attackDetection.udp.packetPerSecond", problem.Location);
        Assert.Contains("\"packetsPerSecond\"", problem.Message);
    }

    [Fact]
    public void Key_that_only_differs_in_casing_is_reported_with_a_suggestion()
    {
        var problem = ParseUnknownKey("""{ "Mode": "monitor" }""");

        Assert.Equal("Mode", problem.Location);
        Assert.Contains("\"mode\"", problem.Message);
    }

    [Fact]
    public void Unrelated_key_is_reported_without_a_misleading_suggestion()
    {
        var problem = ParseUnknownKey("""{ "warnaFavorit": "biru" }""");

        Assert.Equal("warnaFavorit", problem.Location);
        Assert.DoesNotContain("Maksud Anda", problem.Message);
    }

    [Fact]
    public void Unknown_key_leaves_the_other_settings_usable()
    {
        var result = ConfigParser.Parse("""{ "fiturVersiBaru": 1, "monitor": { "summaryMinutes": 12 } }""", RdpPorts);

        Assert.Equal(12, result.Config?.Monitor.SummaryMinutes);
        Assert.Single(result.Problems);
    }

    [Fact]
    public void Duplicate_key_is_rejected()
    {
        var problem = ParseSingleProblem("""{ "monitor": { "summaryMinutes": 5, "summaryMinutes": 6 } }""");

        Assert.Equal("monitor.summaryMinutes", problem.Location);
    }

    [Fact]
    public void All_problems_are_reported_at_once()
    {
        var result = ConfigParser.Parse("""
            {
              "mode": "galak",
              "game": { "udpPorts": [] },
              "logging": { "retentionDays": 0, "warna": true }
            }
            """, RdpPorts);

        Assert.Null(result.Config);
        Assert.Equal(
            ["mode", "game.udpPorts", "logging.retentionDays", "logging.warna"],
            result.Problems.Select(p => p.Location));
    }

    [Theory]
    [InlineData("""{ "monitor": { "summaryMinutes": "20000" } }""", "monitor.summaryMinutes")]
    [InlineData("""{ "monitor": { "summaryMinutes": 1.5 } }""", "monitor.summaryMinutes")]
    [InlineData("""{ "monitor": { "summaryMinutes": null } }""", "monitor.summaryMinutes")]
    [InlineData("""{ "monitor": { "summaryMinutes": 99999999999999 } }""", "monitor.summaryMinutes")]
    [InlineData("""{ "attackDetection": [] }""", "attackDetection")]
    [InlineData("""{ "attackDetection": { "udp": 9000 } }""", "attackDetection.udp")]
    [InlineData("""{ "mode": 1 }""", "mode")]
    [InlineData("""{ "logging": { "directory": "   " } }""", "logging.directory")]
    [InlineData("""{ "logging": { "directory": "log\u0000gtps" } }""", "logging.directory")]
    [InlineData("""{ "game": { "udpPorts": 17091 } }""", "game.udpPorts")]
    [InlineData("""{ "game": { "udpPorts": ["17091"] } }""", "game.udpPorts")]
    public void Value_of_the_wrong_kind_is_rejected_at_its_location(string json, string location)
    {
        Assert.Equal(location, ParseSingleProblem(json).Location);
    }

    [Theory]
    [InlineData("monitor", "statusEverySeconds", 0, 3600)]
    [InlineData("monitor", "summaryMinutes", 1, 1440)]
    [InlineData("logging", "maxFileSizeMb", 1, 500, """, "maxTotalSizeMb": 1000""")]
    [InlineData("logging", "maxTotalSizeMb", 20, 100_000, """, "maxFileSizeMb": 1""")]
    [InlineData("logging", "retentionDays", 1, 365)]
    public void Numbers_are_accepted_only_inside_their_range(string section, string key, int min, int max, string others = "")
    {
        string Json(int value) => $$"""{ "{{section}}": { "{{key}}": {{value}}{{others}} } }""";

        Assert.Empty(ConfigParser.Parse(Json(min), RdpPorts).Problems);
        Assert.Empty(ConfigParser.Parse(Json(max), RdpPorts).Problems);
        Assert.Equal($"{section}.{key}", ParseSingleProblem(Json(min - 1)).Location);
        Assert.Equal($"{section}.{key}", ParseSingleProblem(Json(max + 1)).Location);
    }

    [Theory]
    [InlineData("packetsPerSecond", 100, 10_000_000)]
    [InlineData("startAfterSeconds", 1, 300)]
    [InlineData("stopAfterSeconds", 5, 3600)]
    public void Attack_limits_are_accepted_only_inside_their_range(string key, int min, int max)
    {
        string Json(int value) => $$"""{ "attackDetection": { "udp": { "{{key}}": {{value}} } } }""";

        Assert.Empty(ConfigParser.Parse(Json(min), RdpPorts).Problems);
        Assert.Empty(ConfigParser.Parse(Json(max), RdpPorts).Problems);
        Assert.Equal($"attackDetection.udp.{key}", ParseSingleProblem(Json(min - 1)).Location);
        Assert.Equal($"attackDetection.udp.{key}", ParseSingleProblem(Json(max + 1)).Location);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[0]")]
    [InlineData("[65536]")]
    [InlineData("[17091, 17091]")]
    [InlineData("[1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17]")]
    public void Invalid_game_port_lists_are_rejected(string ports)
    {
        var problem = ParseSingleProblem($$"""{ "game": { "udpPorts": {{ports}} } }""");

        Assert.Equal("game.udpPorts", problem.Location);
    }

    [Theory]
    [InlineData(3389)]
    [InlineData(50123)]
    public void Game_port_may_never_be_a_remote_desktop_port(int port)
    {
        var problem = ParseSingleProblem($$"""{ "game": { "udpPorts": [17091, {{port}}] } }""");

        Assert.Equal("game.udpPorts", problem.Location);
        Assert.Contains("RDP", problem.Message);
    }

    [Fact]
    public void Total_log_size_must_leave_room_for_older_files()
    {
        var problem = ParseSingleProblem("""{ "logging": { "maxFileSizeMb": 50, "maxTotalSizeMb": 99 } }""");

        Assert.Equal("logging.maxTotalSizeMb", problem.Location);
        Assert.Contains("100", problem.Message);
        ParseValid("""{ "logging": { "maxFileSizeMb": 50, "maxTotalSizeMb": 100 } }""");
    }

    [Fact]
    public void Syntax_error_points_at_the_line_as_seen_in_an_editor()
    {
        var problem = ParseSingleProblem("{\n  \"mode\": \"monitor\"\n  \"game\": {}\n}");

        Assert.StartsWith("baris 3", problem.Location);
    }

    [Theory]
    [InlineData("""C:\logs""")]
    [InlineData("""C:\users\admin\logs""")]
    [InlineData("""D:\udp-logs""")]
    [InlineData("""D:\udada""")]
    public void Single_backslash_in_a_windows_path_gets_a_specific_hint(string folder)
    {
        var problem = ParseSingleProblem($$"""{ "logging": { "directory": "{{folder}}" } }""");

        Assert.Contains(@"\\", problem.Message);
    }

    [Fact]
    public void Fraction_is_not_mistaken_for_a_number_with_dots()
    {
        var problem = ParseSingleProblem("""{ "monitor": { "summaryMinutes": 0.500 } }""");

        Assert.Contains("bilangan bulat", problem.Message);
    }

    [Fact]
    public void Correct_double_backslash_is_not_blamed_for_another_mistake()
    {
        var problem = ParseSingleProblem("""{ "logging": { "directory": "C:\\logs"; } }""");

        Assert.Contains("Periksa koma", problem.Message);
    }

    [Theory]
    [InlineData("30.000", "30000")]
    [InlineData("1.000.000", "1000000")]
    public void Number_written_with_dots_is_explained(string written, string expected)
    {
        var problem = ParseSingleProblem($$"""{ "attackDetection": { "udp": { "packetsPerSecond": {{written}} } } }""");

        Assert.Contains("tanpa titik", problem.Message);
        Assert.Contains(expected, problem.Message);
    }

    [Fact]
    public void Folder_name_damaged_by_the_wrong_encoding_is_refused()
    {
        var problem = ParseSingleProblem("""{ "logging": { "directory": "D:/Caf\uFFFD" } }""");

        Assert.Contains("UTF-8", problem.Message);
    }

    [Fact]
    public void Level_that_would_hide_attacks_is_refused()
    {
        Assert.Equal("logging.level", ParseSingleProblem("""{ "logging": { "level": "error" } }""").Location);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("[]")]
    [InlineData("\"monitor\"")]
    public void Anything_that_is_not_an_object_is_rejected(string json)
    {
        ParseSingleProblem(json);
    }

    private static GuardConfig ParseValid(string json)
    {
        var result = ConfigParser.Parse(json, RdpPorts);
        Assert.Empty(result.Problems);
        Assert.NotNull(result.Config);
        return result.Config;
    }

    private static ConfigProblem ParseUnknownKey(string json)
    {
        var result = ConfigParser.Parse(json, RdpPorts);
        Assert.NotNull(result.Config);
        return Assert.Single(result.Problems);
    }

    private static ConfigProblem ParseSingleProblem(string json)
    {
        var result = ConfigParser.Parse(json, RdpPorts);
        Assert.Null(result.Config);
        return Assert.Single(result.Problems);
    }
}
