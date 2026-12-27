using GtpsGuard.Configuration;
using GtpsGuard.Storage;
using GtpsGuard.Web;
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
        Assert.False(config.Web.Enabled);
        Assert.Equal([80, 443], config.Web.Ports);
        Assert.True(config.Web.LoginPaths.Contains("/growtopia/server_data.php"));
        Assert.True(config.UdpFilter.Enabled);
        Assert.Empty(config.Access.Whitelist);
        Assert.Empty(config.Access.Blacklist);
        Assert.Equal([10, 60, 1440], config.Ban.Minutes);
        Assert.Equal(LogLevel.Information, config.Logging.Level);
        Assert.Equal("logs", config.Logging.Directory);
    }

    [Fact]
    public void Every_setting_is_read_from_the_file()
    {
        var config = ParseValid("""
            {
              "mode": "protect",
              "game": { "udpPorts": [17091, 17092], "slots": 1024 },
              "web": {
                "enabled": true, "listenAddress": "203.0.113.10", "httpPorts": [8080], "httpsPorts": [8443, 9443],
                "upstream": "http://127.0.0.1:9000", "certificates": ["satu.pfx", "C:/ssl/dua.pfx"],
                "trustedProxies": ["198.51.100.0/24"], "loginPaths": ["/masuk"], "assetPaths": ["/file/"],
                "limits": {
                  "requestsPerSecondPerIp": 11, "loginsPerSecondPerIp": 12, "assetsPerSecondPerIp": 13,
                  "newConnectionsPerSecondPerIp": 14, "connectionsPerIp": 15, "connections": 116,
                  "upstreamRequests": 17, "bodyKilobytes": 18, "refusedPerMinuteToBan": 0
                },
                "timeouts": { "headersSeconds": 5, "idleSeconds": 6, "upstreamSeconds": 7, "slowestBytesPerSecond": 8 }
              },
              "udpFilter": {
                "enabled": false, "packetsPerSecondPerIp": 1500, "kilobytesPerSecondPerIp": 900, "connectionsPerIp": 12
              },
              "access": { "whitelist": ["203.0.113.7"], "blacklist": ["198.51.100.0/24", "2001:db8::/32"] },
              "ban": { "minutes": [5, 30], "forgetAfterHours": 48 },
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

        Assert.Equal(GuardMode.Protect, config.Mode);
        Assert.Equal([17091, 17092], config.Game.UdpPorts);
        Assert.Equal(1024, config.Game.Slots);
        Assert.True(config.Web.Enabled);
        Assert.Equal("203.0.113.10", config.Web.ListenAddress?.ToString());
        Assert.Equal([8080, 8443, 9443], config.Web.Ports);
        Assert.Equal([8443, 9443], config.Web.HttpsPorts);
        Assert.Equal("http://127.0.0.1:9000/", config.Web.Upstream.ToString());
        Assert.Equal(["satu.pfx", "C:/ssl/dua.pfx"], config.Web.Certificates);
        Assert.Equal("198.51.100.0/24", Assert.Single(config.Web.TrustedProxies.Ranges).ToString());
        Assert.Equal(["/masuk"], config.Web.LoginPaths.Paths);
        Assert.Equal(["/file/"], config.Web.AssetPaths.Paths);
        Assert.Equal(
            new WebLimitsConfig
            {
                RequestsPerSecondPerIp = 11,
                LoginsPerSecondPerIp = 12,
                AssetsPerSecondPerIp = 13,
                NewConnectionsPerSecondPerIp = 14,
                ConnectionsPerIp = 15,
                Connections = 116,
                UpstreamRequests = 17,
                BodyKilobytes = 18,
                RefusedPerMinuteToBan = 0
            },
            config.Web.Limits);
        Assert.Equal(
            new WebTimeoutsConfig { HeadersSeconds = 5, IdleSeconds = 6, UpstreamSeconds = 7, SlowestBytesPerSecond = 8 },
            config.Web.Timeouts);
        Assert.False(config.UdpFilter.Enabled);
        Assert.Equal(1500, config.UdpFilter.PacketsPerSecondPerIp);
        Assert.Equal(900, config.UdpFilter.KilobytesPerSecondPerIp);
        Assert.Equal(12, config.UdpFilter.ConnectionsPerIp);
        Assert.Equal(["203.0.113.7"], config.Access.Whitelist.Select(r => r.ToString()));
        Assert.Equal(["198.51.100.0/24", "2001:db8::/32"], config.Access.Blacklist.Select(r => r.ToString()));
        Assert.Equal([5, 30], config.Ban.Minutes);
        Assert.Equal(48, config.Ban.ForgetAfterHours);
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
    [InlineData("""{ "udpFilter": { "enabled": "true" } }""", "udpFilter.enabled")]
    [InlineData("""{ "udpFilter": { "enabled": 1 } }""", "udpFilter.enabled")]
    [InlineData("""{ "access": { "whitelist": "203.0.113.7" } }""", "access.whitelist")]
    [InlineData("""{ "access": { "blacklist": [2030113] } }""", "access.blacklist")]
    [InlineData("""{ "ban": { "minutes": 10 } }""", "ban.minutes")]
    [InlineData("""{ "ban": { "minutes": [] } }""", "ban.minutes")]
    [InlineData("""{ "ban": { "minutes": [10, "60"] } }""", "ban.minutes")]
    [InlineData("""{ "ban": { "minutes": [0] } }""", "ban.minutes")]
    [InlineData("""{ "ban": { "minutes": [43201] } }""", "ban.minutes")]
    [InlineData("""{ "ban": { "minutes": [60, 10] } }""", "ban.minutes")]
    [InlineData("""{ "ban": { "minutes": [1,2,3,4,5,6,7,8,9,10,11] } }""", "ban.minutes")]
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
    [InlineData("udpFilter", "packetsPerSecondPerIp", 100, 1_000_000)]
    [InlineData("udpFilter", "kilobytesPerSecondPerIp", 50, 1_000_000)]
    [InlineData("udpFilter", "connectionsPerIp", 3, 4095)]
    [InlineData("game", "slots", 20, 4095)]
    [InlineData("ban", "forgetAfterHours", 1, 720)]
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

    [Theory]
    [InlineData("httpPorts", "[80, 3389]")]
    [InlineData("httpsPorts", "[443, 3389]")]
    [InlineData("upstream", "\"http://127.0.0.1:3389\"")]
    public void Web_port_may_never_be_a_remote_desktop_port_either(string key, string value)
    {
        var problem = ParseSingleProblem($$"""{ "web": { "{{key}}": {{value}} } }""");

        Assert.Equal($"web.{key}", problem.Location);
        Assert.Contains("RDP", problem.Message);
    }

    [Theory]
    [InlineData("upstream", "\"127.0.0.1:8080\"", "http://127.0.0.1:8080")]
    [InlineData("upstream", "\"ftp://127.0.0.1\"", "http://127.0.0.1:8080")]
    [InlineData("upstream", "\"http://127.0.0.1:8080/login\"", "http://127.0.0.1:8080")]
    [InlineData("upstream", "\"http://a:b@127.0.0.1:8080\"", "http://127.0.0.1:8080")]
    [InlineData("upstream", "8080", "http://127.0.0.1:8080")]
    [InlineData("listenAddress", "\"server saya\"", "203.0.113.10")]
    [InlineData("listenAddress", "80", "203.0.113.10")]
    [InlineData("loginPaths", "[\"player\"]", "diawali garis miring")]
    [InlineData("loginPaths", "[\"/player?a=1\"]", "diawali garis miring")]
    [InlineData("assetPaths", "\"/cache/\"", "daftar")]
    [InlineData("certificates", "[\"\"]", "sertifikat.pfx")]
    [InlineData("certificates", "[443]", "sertifikat.pfx")]
    [InlineData("httpPorts", "[80, 80]", "lebih dari sekali")]
    [InlineData("httpsPorts", "[80]", "sudah ada di httpPorts")]
    [InlineData("limits", "{ \"refusedPerMinuteToBan\": 5 }", "minimal 30, atau 0")]
    public void Wrong_web_setting_is_explained(string key, string value, string hint)
    {
        var problem = ParseSingleProblem($$"""{ "web": { "{{key}}": {{value}} } }""");

        Assert.StartsWith($"web.{key}", problem.Location);
        Assert.Contains(hint, problem.Message);
    }

    [Fact]
    public void Under_attack_mode_browser_names_ranges_and_protected_areas_are_read()
    {
        var hash = PasswordHash.Create("rahasia", 100_000);
        var config = ParseValid($$"""
            {
              "web": {
                "underAttack": { "mode": "on", "difficulty": 20, "passMinutes": 30, "logSolved": false, "logFailed": false },
                "userAgents": { "whitelist": ["UbiServices_SDK"], "blacklist": ["sqlmap", "(kosong)"] },
                "range": { "default": "block", "paths": { "/cache/": "allow" } },
                "protectedAreas": [{ "path": "/admin/", "users": { "budi": "{{hash}}" } }]
              },
              "attackDetection": { "web": { "requestsPerSecond": 50, "startAfterSeconds": 3, "stopAfterSeconds": 30 } }
            }
            """);

        Assert.Equal(
            new UnderAttackConfig { Mode = AttackSetting.On, Difficulty = 20, PassMinutes = 30, LogSolved = false, LogFailed = false },
            config.Web.UnderAttack);
        Assert.Equal(["UbiServices_SDK"], config.Web.AllowedUserAgents.Parts);
        Assert.Equal(["sqlmap", "(kosong)"], config.Web.BlockedUserAgents.Parts);
        Assert.True(config.Web.Range.IsAccepted("/cache/a", "bytes=0-1,3-4"));
        Assert.False(config.Web.Range.IsAccepted("/", "bytes=0-1"));
        var area = Assert.Single(config.Web.ProtectedAreas);
        Assert.True(area.Path.Contains("/admin/x"));
        Assert.Equal(hash, area.Users["budi"]);
        Assert.Equal(new WebAttackConfig { RequestsPerSecond = 50, StartAfterSeconds = 3, StopAfterSeconds = 30 }, config.AttackDetection.Web);
    }

    [Theory]
    [InlineData("underAttack", "{ \"mode\": \"nyala\" }", "web.underAttack.mode", "\"auto\", \"on\", \"off\"")]
    [InlineData("underAttack", "{ \"difficulty\": 40 }", "web.underAttack.difficulty", "10 sampai 24")]
    [InlineData("userAgents", "{ \"blacklist\": [\" \"] }", "web.userAgents.blacklist", "sqlmap")]
    [InlineData("range", "{ \"paths\": { \"cache\": \"allow\" } }", "web.range.paths.cache", "garis miring")]
    [InlineData("range", "{ \"paths\": { \"/cache/\": \"boleh\" } }", "web.range.paths./cache/", "\"limit\"")]
    [InlineData("range", "{ \"paths\": [\"/cache/\"] }", "web.range.paths", "/cache/")]
    [InlineData("protectedAreas", "{ \"path\": \"/admin/\" }", "web.protectedAreas", "daftar")]
    [InlineData("protectedAreas", "[\"/admin/\"]", "web.protectedAreas[1]", "{ dan }")]
    [InlineData("protectedAreas", "[{ \"path\": \"/admin/\", \"users\": { \"budi\": \"rahasia\" } }]", "web.protectedAreas[1].users.budi", "--password")]
    [InlineData("protectedAreas", "[{ \"path\": \"/admin/\", \"users\": {} }]", "web.protectedAreas[1].users", "minimal satu")]
    public void Wrong_setting_for_visitors_is_explained(string key, string value, string location, string hint)
    {
        var problem = ParseSingleProblem($$"""{ "web": { "{{key}}": {{value}} } }""");

        Assert.Equal(location, problem.Location);
        Assert.Contains(hint, problem.Message);
    }

    [Fact]
    public void Storage_settings_are_read()
    {
        var storage = ParseValid("""
            {
              "storage": {
                "type": "redis", "server": "[2001:db8::5]:6380", "tls": true, "user": "guard", "database": 3,
                "prefix": "server-1", "compression": "zstd", "syncSeconds": 30
              }
            }
            """).Storage;

        Assert.Equal(
            new StorageConfig
            {
                Type = StorageKind.Redis,
                Host = "2001:db8::5",
                Port = 6380,
                Tls = true,
                User = "guard",
                Database = 3,
                Prefix = "server-1",
                Compression = CompressionKind.Zstd,
                SyncSeconds = 30
            },
            storage);
        Assert.Equal("[2001:db8::5]:6380", storage.Address);
        Assert.Equal(StorageKind.Memory, ParseValid("{}").Storage.Type);
    }

    [Theory]
    [InlineData("type", "\"mysql\"", "\"memcached\"")]
    [InlineData("server", "\"127.0.0.1\"", "127.0.0.1:6379")]
    [InlineData("server", "\"redis://127.0.0.1:6379\"", "127.0.0.1:6379")]
    [InlineData("server", "\"127.0.0.1:70000\"", "127.0.0.1:6379")]
    [InlineData("prefix", "\"\"", "huruf, angka")]
    [InlineData("prefix", "\"a b\"", "huruf, angka")]
    [InlineData("compression", "\"rar\"", "\"snappy\"")]
    [InlineData("syncSeconds", "1", "5 sampai 3600")]
    public void Wrong_storage_setting_is_explained(string key, string value, string hint)
    {
        var problem = ParseSingleProblem($$"""{ "storage": { "{{key}}": {{value}} } }""");

        Assert.Equal($"storage.{key}", problem.Location);
        Assert.Contains(hint, problem.Message);
    }

    [Fact]
    public void Password_in_the_config_is_not_accepted()
    {
        Assert.Equal("storage.password", ParseUnknownKey("""{ "storage": { "password": "rahasia" } }""").Location);
    }

    [Fact]
    public void Protected_area_without_a_path_is_refused()
    {
        var hash = PasswordHash.Create("rahasia", 100_000);

        var problem = ParseSingleProblem($$"""{ "web": { "protectedAreas": [{ "users": { "budi": "{{hash}}" } }] } }""");

        Assert.Equal("web.protectedAreas[1].path", problem.Location);
    }

    [Fact]
    public void Https_needs_a_certificate_only_when_the_proxy_is_on()
    {
        ParseValid("""{ "web": { "enabled": false } }""");
        ParseValid("""{ "web": { "enabled": true, "httpsPorts": [] } }""");

        Assert.Equal("web.certificates", ParseSingleProblem("""{ "web": { "enabled": true } }""").Location);
        Assert.Equal(
            "web.httpPorts",
            ParseSingleProblem("""{ "web": { "enabled": true, "httpPorts": [], "httpsPorts": [] } }""").Location);
    }

    [Theory]
    [InlineData("", "https://127.0.0.1:443", false)]
    [InlineData("", "https://localhost:443", false)]
    [InlineData("127.0.0.1", "https://127.0.0.1:443", false)]
    [InlineData("203.0.113.10", "https://203.0.113.10:443", false)]
    [InlineData("203.0.113.10", "https://127.0.0.1:443", true)]
    [InlineData("", "https://127.0.0.1:8444", true)]
    public void Requests_may_not_be_sent_back_to_the_proxy_itself(string listenAddress, string upstream, bool isAllowed)
    {
        var json = $$"""{ "web": { "listenAddress": "{{listenAddress}}", "upstream": "{{upstream}}" } }""";

        if (isAllowed)
            ParseValid(json);
        else
            Assert.Contains("port GTPS-GUARD sendiri", ParseSingleProblem(json).Message);
    }

    [Theory]
    [InlineData("whitelist")]
    [InlineData("blacklist")]
    public void Every_wrong_address_in_a_list_is_named(string list)
    {
        var result = ConfigParser.Parse(
            $$"""{ "access": { "{{list}}": ["203.0.113.7", "203.0.113", "10.0.0.0/7", "203.0.113.9/24"] } }""", RdpPorts);

        Assert.Null(result.Config);
        Assert.All(result.Problems, problem => Assert.Equal($"access.{list}", problem.Location));
        Assert.Collection(
            result.Problems,
            problem => Assert.Contains("\"203.0.113\"", problem.Message),
            problem => Assert.Contains("terlalu lebar", problem.Message),
            problem => Assert.Contains("203.0.113.0/24", problem.Message));
    }

    [Fact]
    public void Own_computer_cannot_be_put_on_the_blacklist()
    {
        Assert.Contains("komputer ini", ParseSingleProblem("""{ "access": { "blacklist": ["::1"] } }""").Message);
        ParseValid("""{ "access": { "whitelist": ["127.0.0.1"] } }""");
    }

    [Fact]
    public void Long_list_of_wrong_addresses_does_not_flood_the_screen()
    {
        var addresses = string.Join(',', Enumerable.Repeat("\"salah\"", 500));
        var result = ConfigParser.Parse($$"""{ "access": { "blacklist": [{{addresses}}] } }""", RdpPorts);

        Assert.Equal(11, result.Problems.Count);
        Assert.Contains("490", result.Problems[^1].Message);
    }

    [Fact]
    public void Address_list_has_a_maximum_length()
    {
        string Json(int count) =>
            $$"""{ "access": { "blacklist": [{{string.Join(',', Enumerable.Repeat("\"203.0.113.7\"", count))}}] } }""";

        ParseValid(Json(5_000));
        Assert.Contains("5000", ParseSingleProblem(Json(5_001)).Message);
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
