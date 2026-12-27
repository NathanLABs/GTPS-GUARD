using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.App;

public class StartupOptionsTests
{
    private const string Folder = @"C:\guard";

    [Fact]
    public void Without_arguments_the_config_next_to_the_exe_is_used()
    {
        Assert.Equal(new StartupOptions(StartupAction.Run, @"C:\guard\config.json"), StartupOptions.Parse([], Folder));
    }

    [Fact]
    public void Another_config_file_can_be_chosen()
    {
        Assert.Equal(
            new StartupOptions(StartupAction.Run, @"D:\lain\server2.json"),
            StartupOptions.Parse(["--config", "D:/lain/server2.json"], Folder));
    }

    [Fact]
    public void Folder_instead_of_a_config_file_is_rejected()
    {
        using var folder = new TempFolder();

        var options = StartupOptions.Parse(["--config", folder.FullPath], Folder);

        Assert.Equal(StartupAction.Reject, options.Action);
        Assert.Contains("bukan folder", options.Message);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("/?")]
    public void Help_is_recognised(string argument)
    {
        Assert.Equal(StartupAction.ShowHelp, StartupOptions.Parse([argument], Folder).Action);
    }

    [Fact]
    public void Version_is_recognised()
    {
        Assert.Equal(StartupAction.ShowVersion, StartupOptions.Parse(["--version"], Folder).Action);
    }

    [Fact]
    public void Cleaning_up_the_firewall_is_recognised()
    {
        Assert.Equal(StartupAction.CleanUp, StartupOptions.Parse(["--cleanup"], Folder).Action);
        Assert.Equal(StartupAction.Reject, StartupOptions.Parse(["--cleanup", "sekarang"], Folder).Action);
        Assert.Equal(StartupAction.HashPassword, StartupOptions.Parse(["--password"], Folder).Action);
    }

    [Fact]
    public void Secret_can_be_stored_for_the_usual_or_another_config()
    {
        var usual = StartupOptions.Parse(["--secret", "cert-password"], Folder);
        var other = StartupOptions.Parse(["--config", "D:/lain/server2.json", "--secret", "cert-password"], Folder);

        Assert.Equal((StartupAction.SetSecret, @"C:\guard\config.json", "cert-password"), (usual.Action, usual.ConfigPath, usual.SecretName));
        Assert.Equal((StartupAction.SetSecret, @"D:\lain\server2.json"), (other.Action, other.ConfigPath));
        Assert.Contains("cert-password", StartupOptions.Parse(["--secret", "ngawur"], Folder).Message);
    }

    [Fact]
    public void Pem_files_are_taken_from_the_folder_the_command_is_typed_in()
    {
        var options = StartupOptions.Parse(["--pem", "server.crt", "D:/ssl/server.key"], Folder);

        Assert.Equal((StartupAction.ImportPem, @"C:\guard\config.json"), (options.Action, options.ConfigPath));
        Assert.Equal((Path.GetFullPath("server.crt"), @"D:\ssl\server.key"), (options.PemCertificate, options.PemKey));
    }

    [Fact]
    public void Command_may_be_written_with_or_without_quotes()
    {
        Assert.Equal("mode protect", StartupOptions.Parse(["--command", "mode", "protect"], Folder).Command);
        Assert.Equal("mode protect", StartupOptions.Parse(["--command", "mode protect"], Folder).Command);
        Assert.Equal(StartupAction.SendCommand, StartupOptions.Parse(["--command", "status"], Folder).Action);
    }

    [Theory]
    [InlineData("--konfig")]
    [InlineData("--command")]
    [InlineData("--pem", "server.crt")]
    [InlineData("--secret")]
    [InlineData("status")]
    [InlineData("--config")]
    [InlineData("--config", "")]
    [InlineData("--config", "a\0b")]
    public void Unusable_arguments_are_rejected_with_an_explanation(params string[] arguments)
    {
        var options = StartupOptions.Parse(arguments, Folder);

        Assert.Equal(StartupAction.Reject, options.Action);
        Assert.NotEmpty(options.Message);
    }
}
