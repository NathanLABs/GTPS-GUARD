using GtpsGuard.Hosting;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.App;

public sealed class ServiceFailureNoteTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Reason_for_not_starting_is_left_in_a_file_and_disappears_after_a_good_start()
    {
        var path = _folder.PathOf("gagal-mulai.txt");
        using (var note = new ServiceFailureNote(_folder.PathOf("config.json")))
        {
            Console.Error.WriteLine("config belum benar");
            note.Finish(2);
        }

        Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\r\nconfig belum benar", File.ReadAllText(path));

        using (var note = new ServiceFailureNote(_folder.PathOf("config.json")))
            note.Finish(0);

        Assert.False(File.Exists(path));
    }
}
