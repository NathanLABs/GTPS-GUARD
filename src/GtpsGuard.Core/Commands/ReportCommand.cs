namespace GtpsGuard.Commands;

public sealed class ReportCommand(Func<string> createReport) : IGuardCommand
{
    public string Name => "report";

    public string Arguments => "";

    public string Description => "membuat .zip laporan untuk dikirim saat ada masalah";

    public string Execute(IReadOnlyList<string> arguments) =>
        $"Laporan dibuat di {createReport()}. Alamat IP sudah disamarkan dan password dihapus, tapi baca dulu isinya sebelum dikirim ke orang lain.";
}
