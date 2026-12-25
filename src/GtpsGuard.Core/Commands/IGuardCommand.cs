namespace GtpsGuard.Commands;

/// <summary>Satu perintah yang bisa diketik pemilik server.</summary>
public interface IGuardCommand
{
    string Name { get; }

    /// <summary>Contoh: "[monitor|protect]". Kosong bila perintah tidak menerima tambahan apa pun.</summary>
    string Arguments { get; }

    string Description { get; }

    /// <returns>Jawaban yang ditampilkan ke pemilik server.</returns>
    string Execute(IReadOnlyList<string> arguments);
}
