using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace GtpsGuard.Control;

// jalur perintah buat GTPS-GUARD yang jalan sebagai layanan, soalnya layanan gak punya jendela
internal static class ControlPipe
{
    public const string Name = "GTPS-GUARD";

    private const int LargestMessage = 1024 * 1024;

    public static NamedPipeServerStream Listen(string name, bool isFirst)
    {
        var security = new PipeSecurity();
        List<IdentityReference> allowed =
        [
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)
        ];
        if (!Environment.IsPrivilegedProcess)
            allowed.Add(WindowsIdentity.GetCurrent().User!);

        foreach (var who in allowed)
            security.AddAccessRule(new PipeAccessRule(who, PipeAccessRights.FullControl, AccessControlType.Allow));

        // pipe Windows aslinya bisa dibuka dari komputer lain
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));

        return NamedPipeServerStreamAcl.Create(
            name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | (isFirst ? PipeOptions.FirstPipeInstance : PipeOptions.None), 0, 0, security);
    }

    public static async Task<NamedPipeClientStream> ConnectAsync(string name, TimeSpan patience, CancellationToken cancellation)
    {
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
        try
        {
            await pipe.ConnectAsync(patience, cancellation);
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync();
            throw;
        }
    }

    public static async Task WriteAsync(Stream pipe, string text, CancellationToken cancellation)
    {
        var body = Encoding.UTF8.GetBytes(text);
        var message = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(message, body.Length);
        body.CopyTo(message, 4);
        await pipe.WriteAsync(message, cancellation);
    }

    // null = ditutup dari sana
    public static async Task<string?> ReadAsync(Stream pipe, CancellationToken cancellation)
    {
        var header = new byte[4];
        if (await pipe.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellation) < header.Length)
            return null;

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 0 or > LargestMessage)
            throw new InvalidDataException("Pesan di jalur perintah terlalu panjang");

        var body = new byte[length];
        await pipe.ReadExactlyAsync(body, cancellation);
        return Encoding.UTF8.GetString(body);
    }
}
