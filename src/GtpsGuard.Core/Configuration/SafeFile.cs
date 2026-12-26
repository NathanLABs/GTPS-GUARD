using System.Text;

namespace GtpsGuard.Configuration;

internal static class SafeFile
{
    // tulis ke file sementara dulu, jadi mati listrik di tengah jalan gak ngerusak yang lama
    public static void Write(string path, string text)
    {
        var temporary = path + ".tmp";
        using (var file = new FileStream(temporary, FileMode.Create))
        {
            file.Write(Encoding.UTF8.GetBytes(text));
            file.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }
}
