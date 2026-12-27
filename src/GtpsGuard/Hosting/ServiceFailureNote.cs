using System.Globalization;
using System.Text;

namespace GtpsGuard.Hosting;

// layanan gak punya jendela, jadi alasan gagal mulainya dititip di file
internal sealed class ServiceFailureNote : IDisposable
{
    public const string FileName = "gagal-mulai.txt";

    private readonly string _path;
    private readonly TextWriter _original = Console.Error;
    private readonly StringWriter _messages = new();

    public ServiceFailureNote(string configPath)
    {
        _path = Path.Combine(Path.GetDirectoryName(configPath) is { Length: > 0 } folder ? folder : AppContext.BaseDirectory, FileName);
        Console.SetError(_messages);
        TryDelete();
    }

    public void Finish(int exitCode)
    {
        if (exitCode == 0)
            return;

        try
        {
            var text = string.Create(CultureInfo.InvariantCulture, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}{_messages}");
            File.WriteAllText(_path, text, Encoding.UTF8);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // foldernya gak bisa ditulis, ya sudah
        }
    }

    public void Dispose() => Console.SetError(_original);

    private void TryDelete()
    {
        try
        {
            File.Delete(_path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // yang lama ketinggalan, nanti ditimpa
        }
    }
}
