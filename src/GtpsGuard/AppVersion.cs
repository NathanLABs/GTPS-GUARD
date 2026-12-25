using System.Reflection;

namespace GtpsGuard;

internal static class AppVersion
{
    public static string Text { get; } = Describe(
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);

    private static string Describe(string version) => version.Split('+') switch
    {
        [var number, { Length: >= 7 } commit] => $"{number} ({commit[..7]})",
        [var number, ..] => number,
        _ => version
    };
}
