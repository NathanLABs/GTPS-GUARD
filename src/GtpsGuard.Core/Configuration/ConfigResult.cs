namespace GtpsGuard.Configuration;

public sealed record ConfigProblem(string Location, string Message, bool IsUnknownKey = false)
{
    public override string ToString() => $"{Location}: {Message}";
}

/// <summary>
/// Hasil membaca config. <see cref="Config"/> tetap terisi bila satu-satunya masalah adalah kunci yang
/// tidak dikenal, supaya config dari versi lain tidak membuat tool gagal menyala.
/// </summary>
public sealed record ConfigResult(GuardConfig? Config, IReadOnlyList<ConfigProblem> Problems);
