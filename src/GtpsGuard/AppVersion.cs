using System.Reflection;

namespace GtpsGuard;

internal static class AppVersion
{
    /// <summary>Contoh: "1.0.0-alpha.1 (6ca303f)". Bagian dalam kurung adalah commit yang dipakai saat build.</summary>
    public static string Text { get; } = Describe(
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);

    private static string Describe(string version) => version.Split('+') switch
    {
        [var number, { Length: >= 7 } commit] => $"{number} ({commit[..7]})",
        [var number, ..] => number,
        _ => version
    };
}
