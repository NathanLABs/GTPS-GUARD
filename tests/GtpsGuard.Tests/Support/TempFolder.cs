namespace GtpsGuard.Tests.Support;

internal sealed class TempFolder : IDisposable
{
    public string FullPath { get; } = Directory.CreateTempSubdirectory("gtpsguard-").FullName;

    public string PathOf(string fileName) => Path.Combine(FullPath, fileName);

    public void Dispose() => Directory.Delete(FullPath, recursive: true);
}
