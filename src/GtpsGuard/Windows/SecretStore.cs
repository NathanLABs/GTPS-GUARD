using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace GtpsGuard.Windows;

// dikunci pakai DPAPI, jadi file ini gak ada gunanya kalau disalin ke komputer lain
internal sealed class SecretStore(string path)
{
    public const string CertificatePassword = "cert-password";

    public const string StoragePassword = "storage-password";
    public const string StorageKey = "storage-key";
    public const string DiscordWebhook = "discord-webhook";

    // dibuat sendiri, jadi gak perlu muncul di --secret
    public const string CookieKey = "cookie-key";

    public static readonly IReadOnlyDictionary<string, string> Known = new Dictionary<string, string>
    {
        [CertificatePassword] = "password file sertifikat .pfx",
        [StoragePassword] = "password Redis atau Memcached",
        [DiscordWebhook] = "alamat webhook Discord",
        [StorageKey] = "kalimat rahasia yang sama di semua server yang berbagi penyimpanan"
    };

    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("GTPS-GUARD");

    private readonly Lock _lock = new();

    public static string PathFor(string configPath) => Path.ChangeExtension(configPath, ".secrets.json");

    public static string VariableFor(string name) => $"GTPSGUARD_{name.ToUpperInvariant().Replace('-', '_')}";

    // environment variable menang, null = belum diisi
    public string? Read(string name)
    {
        if (Environment.GetEnvironmentVariable(VariableFor(name)) is { Length: > 0 } fromVariable)
            return fromVariable;

        lock (_lock)
        {
            try
            {
                return ReadAll().TryGetValue(name, out var locked)
                    ? Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(locked), Purpose, DataProtectionScope.LocalMachine))
                    : null;
            }
            catch (Exception error) when (error is CryptographicException or FormatException or JsonException)
            {
                // file dari komputer lain, jadi harus diisi ulang di sini
                return null;
            }
        }
    }

    // kunci acak, beda di tiap pemasangan
    public byte[] ReadOrCreateKey(string name, Action<Exception> onUnsaved)
    {
        if (Read(name) is { } text && TryDecode(text) is { Length: 32 } key)
            return key;

        var created = RandomNumberGenerator.GetBytes(32);
        try
        {
            Write(name, Convert.ToBase64String(created));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            onUnsaved(error);
        }

        return created;
    }

    public void Write(string name, string value)
    {
        lock (_lock)
        {
            var all = ReadAllOrNothing();
            if (value.Length == 0)
                all.Remove(name);
            else
                all[name] = Convert.ToBase64String(
                    ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Purpose, DataProtectionScope.LocalMachine));

            var temporary = path + ".tmp";
            File.Delete(temporary);
            using (var file = new FileInfo(temporary).Create(
                FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, bufferSize: 4096, FileOptions.WriteThrough, OnlyAdministrators()))
                JsonSerializer.Serialize(file, all);
            File.Move(temporary, path, overwrite: true);
        }
    }

    private static byte[]? TryDecode(string text)
    {
        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private Dictionary<string, string> ReadAllOrNothing()
    {
        try
        {
            return ReadAll();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private Dictionary<string, string> ReadAll() =>
        File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? [] : [];

    private static FileSecurity OnlyAdministrators()
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        List<IdentityReference> owners =
        [
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)
        ];

        // tanpa Administrator, yang bikin filenya sendiri jadi gak bisa baca lagi
        if (!Environment.IsPrivilegedProcess)
            owners.Add(WindowsIdentity.GetCurrent().User!);

        foreach (var owner in owners)
            security.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl, AccessControlType.Allow));
        return security;
    }
}
