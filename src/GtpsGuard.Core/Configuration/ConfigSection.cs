using System.Text.Json;
using System.Text.RegularExpressions;

namespace GtpsGuard.Configuration;

internal sealed partial class ConfigSection(JsonElement element, string path, List<ConfigProblem> problems)
{
    private static readonly char[] InvalidDirectoryChars = [.. Path.GetInvalidPathChars(), '*', '?', '<', '>', '"'];

    private readonly List<string> _knownKeys = [];

    public T Section<T>(string key, Func<ConfigSection, T> read)
    {
        var hasValue = TryGet(key, out var value);
        if (hasValue && value.ValueKind != JsonValueKind.Object)
        {
            Reject(key, "harus berupa kelompok pengaturan yang diapit { dan }");
            value = default;
        }

        var section = new ConfigSection(value, LocationOf(key), problems);
        var result = read(section);
        section.RejectUnknownKeys();
        return result;
    }

    public int Integer(string key, int fallback, int min, int max)
    {
        if (!TryGet(key, out var value))
            return fallback;

        if (value.ValueKind == JsonValueKind.String)
            return Reject(key, "harus berupa angka tanpa tanda kutip", fallback);

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= min && number <= max)
            return number;

        return Reject(key, DottedNumber().IsMatch(value.GetRawText())
            ? $"tulis angkanya tanpa titik: {value.GetRawText().Replace(".", "")}"
            : $"harus bilangan bulat dari {min} sampai {max}, bukan {Shorten(value)}", fallback);
    }

    public bool Boolean(string key, bool fallback)
    {
        if (!TryGet(key, out var value))
            return fallback;

        return value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : Reject(key, "harus true atau false tanpa tanda kutip", fallback);
    }

    public T Choice<T>(string key, T fallback, IReadOnlyDictionary<string, T> choices, string note = "")
    {
        if (!TryGet(key, out var value))
            return fallback;

        return value.ValueKind == JsonValueKind.String && choices.TryGetValue(value.GetString()!, out var chosen)
            ? chosen
            : Reject(key, $"pilihannya {Quote(choices.Keys)}, bukan {Shorten(value)}. {note}".TrimEnd('.', ' '), fallback);
    }

    public string Directory(string key, string fallback)
    {
        if (!TryGet(key, out var value))
            return fallback;

        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            return Reject(key, "harus berisi nama folder di dalam tanda kutip", fallback);

        // "C:\temp" valid di JSON, tapi \t-nya jadi Tab
        var directory = value.GetString()!;
        if (directory.Contains('\uFFFD'))
            return Reject(key, "ada huruf yang tidak terbaca. Simpan ulang file ini dengan encoding UTF-8", fallback);

        return directory.IndexOfAny(InvalidDirectoryChars) < 0
            ? directory
            : Reject(key, @"berisi karakter yang tidak boleh ada di nama folder. Tulis seperti ""C:/logs"" atau ""C:\\logs""", fallback);
    }

    public IReadOnlyList<int> Ports(string key, IReadOnlyList<int> fallback, int maxCount, IReadOnlySet<int> rdpPorts)
    {
        var ports = TryGet(key, out var value) ? ReadPorts(key, value, fallback, maxCount) : fallback;

        foreach (var port in ports.Where(rdpPorts.Contains))
            Reject(key, $"port {port} dipakai Remote Desktop (RDP) dan tidak boleh disaring");

        return ports;
    }

    public void Reject(string key, string message) => problems.Add(new ConfigProblem(LocationOf(key), message));

    public void RejectUnknownKeys()
    {
        if (element.ValueKind != JsonValueKind.Object)
            return;

        var seen = new HashSet<string>();
        foreach (var property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name))
                Reject(property.Name, "ditulis lebih dari sekali");
            else if (!_knownKeys.Contains(property.Name))
                problems.Add(new ConfigProblem(LocationOf(property.Name), DescribeUnknown(property.Name), IsUnknownKey: true));
        }
    }

    private IReadOnlyList<int> ReadPorts(string key, JsonElement value, IReadOnlyList<int> fallback, int maxCount)
    {
        if (value.ValueKind != JsonValueKind.Array)
            return Reject(key, "harus berupa daftar port, contoh [17091]", fallback);

        var ports = new List<int>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var port) || port is < 1 or > 65535)
                return Reject(key, $"port harus angka 1 sampai 65535, bukan {Shorten(item)}", fallback);

            if (ports.Contains(port))
                return Reject(key, $"port {port} ditulis lebih dari sekali", fallback);

            ports.Add(port);
        }

        return ports.Count >= 1 && ports.Count <= maxCount
            ? ports
            : Reject(key, $"harus berisi 1 sampai {maxCount} port", fallback);
    }

    private T Reject<T>(string key, string message, T fallback)
    {
        Reject(key, message);
        return fallback;
    }

    private bool TryGet(string key, out JsonElement value)
    {
        _knownKeys.Add(key);

        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out value))
        {
            value = default;
            return false;
        }

        if (value.ValueKind != JsonValueKind.Null)
            return true;

        Reject(key, "tidak boleh null. Hapus baris ini kalau ingin memakai nilai bawaan");
        value = default;
        return false;
    }

    private string DescribeUnknown(string key)
    {
        var suggestion = Suggestion.Closest(key, _knownKeys);
        return suggestion is null
            ? $"tidak dikenal. Yang tersedia: {Quote(_knownKeys)}"
            : $"tidak dikenal. Maksud Anda \"{suggestion}\"?";
    }

    private string LocationOf(string key) => path.Length == 0 ? key : $"{path}.{key}";

    private static string Quote(IEnumerable<string> values) => string.Join(", ", values.Select(v => $"\"{v}\""));

    [GeneratedRegex(@"\A[1-9][0-9]{0,2}(\.[0-9]{3})+\z")]
    private static partial Regex DottedNumber();

    private static string Shorten(JsonElement value)
    {
        var text = value.GetRawText();
        return text.Length <= 40 ? text : text[..40] + "...";
    }
}
