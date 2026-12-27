using System.Text.Json;
using System.Text.Json.Serialization;
using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Web;

namespace GtpsGuard.Protection;

public sealed record GuardState
{
    // mode yang terakhir dipilih lewat perintah, dan isi config waktu itu
    public GuardMode? ChosenMode { get; init; }

    public GuardMode ConfigModeThen { get; init; }

    public DateTimeOffset ChosenAt { get; init; }

    public string ConfirmedLimits { get; init; } = "";

    // pilihan perintah attack, dan isi config waktu itu
    public AttackSetting? ChosenAttack { get; init; }

    public AttackSetting ConfigAttackThen { get; init; }

    public IReadOnlyList<AddressRange> Whitelist { get; init; } = [];
}

// yang harus diingat walau server restart, tapi bukan urusan config.json
public sealed class StateStore
{
    private const int ReadAttempts = 20;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        Converters = { new RangeConverter(), new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    private readonly Lock _lock = new();
    private readonly string _path;
    private GuardState _current;
    private volatile bool _isDamaged;

    private StateStore(string path, GuardState state)
    {
        _path = path;
        _current = state;
    }

    public GuardState Current => Volatile.Read(ref _current);

    public bool IsDamaged => _isDamaged;

    public static StateStore Open(string path, out IReadOnlyList<ConfigProblem> problems)
    {
        problems = [];
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path))
                return new StateStore(path, new GuardState());

            var state = JsonSerializer.Deserialize<GuardState>(Read(path), Options);
            return new StateStore(path, state ?? throw new JsonException("kosong"));
        }
        catch (Exception error)
        {
            var reason = error is JsonException ? "isinya rusak" : Wording.Reason(error);
            problems =
            [
                new ConfigProblem(
                    Path.GetFileName(path),
                    $"tidak bisa dibaca: {reason}. Mode monitor dipakai dulu, dan alamat dari perintah whitelist harus ditambahkan lagi.{KeepAside(path)}")
            ];
            return new StateStore(path, new GuardState()) { _isDamaged = true };
        }
    }

    // antivirus atau backup kadang megang file ini sebentar
    private static string Read(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (IOException) when (attempt < ReadAttempts)
            {
                Thread.Sleep(100);
            }
        }
    }

    private static string KeepAside(string path)
    {
        var copy = Path.ChangeExtension(path, ".rusak.json");
        try
        {
            File.Copy(path, copy, overwrite: true);
            return $" Isi lamanya disalin ke {Path.GetFileName(copy)}";
        }
        catch (Exception)
        {
            return "";
        }
    }

    public ConfigProblem? Change(Func<GuardState, GuardState> change)
    {
        lock (_lock)
        {
            var changed = change(_current);
            Volatile.Write(ref _current, changed);
            try
            {
                SafeFile.Write(_path, JsonSerializer.Serialize(changed, Options));
                _isDamaged = false;
                return null;
            }
            catch (Exception error)
            {
                return new ConfigProblem(Path.GetFileName(_path), $"tidak bisa ditulis: {Wording.Reason(error)}");
            }
        }
    }

    private sealed class RangeConverter : JsonConverter<AddressRange>
    {
        public override AddressRange Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && AddressRange.TryParse(reader.GetString()!, out var range, out _)
                ? range
                : throw new JsonException();

        public override void Write(Utf8JsonWriter writer, AddressRange range, JsonSerializerOptions options) =>
            writer.WriteStringValue(range.ToString());
    }
}
