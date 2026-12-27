using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using GtpsGuard.Net;
using GtpsGuard.Web;

namespace GtpsGuard.Configuration;

internal sealed partial class ConfigSection(JsonElement element, string path, List<ConfigProblem> problems)
{
    private const int MostProblemsPerList = 10;
    private const string PathRequirement = "harus diawali garis miring, contoh \"/player/\" untuk semua isi folder itu";

    private static readonly char[] InvalidDirectoryChars = [.. System.IO.Path.GetInvalidPathChars(), '*', '?', '<', '>', '"'];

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

    public T Choice<T>(string key, T fallback, IReadOnlyDictionary<string, T> choices)
    {
        if (!TryGet(key, out var value))
            return fallback;

        return value.ValueKind == JsonValueKind.String && choices.TryGetValue(value.GetString()!, out var chosen)
            ? chosen
            : Reject(key, $"pilihannya {Quote(choices.Keys)}, bukan {Shorten(value)}", fallback);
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

    public IPAddress? OwnAddress(string key)
    {
        if (!TryGet(key, out var value) || (value.ValueKind == JsonValueKind.String && value.GetString()!.Length == 0))
            return null;

        return value.ValueKind == JsonValueKind.String && ClientAddress.TryParse(value.GetString()!, out var address)
            ? IPAddress.Parse(address.ToString())
            : Reject<IPAddress?>(key, "harus alamat IP server ini seperti \"203.0.113.10\", atau \"\" untuk semua alamat", null);
    }

    public Uri ServerUrl(string key, Uri fallback)
    {
        if (!TryGet(key, out var value))
            return fallback;

        return value.ValueKind == JsonValueKind.String
            && Uri.TryCreate(value.GetString(), UriKind.Absolute, out var url)
            && url is { Scheme: "http" or "https", PathAndQuery: "/", Fragment: "", UserInfo: "" }
                ? url
                : Reject(key, $"harus seperti \"http://127.0.0.1:8080\" atau \"https://127.0.0.1:8444\", bukan {Shorten(value)}", fallback);
    }

    public (string Host, int Port) HostAndPort(string key, (string Host, int Port) fallback)
    {
        if (!TryGet(key, out var value))
            return fallback;

        return value.ValueKind == JsonValueKind.String && ServerAddress().Match(value.GetString()!) is { Success: true } match
            && int.Parse(match.Groups["port"].Value, CultureInfo.InvariantCulture) is >= 1 and <= 65535 and var port
                ? (match.Groups["host"].Value.Trim('[', ']'), port)
                : Reject(key, $"harus nama atau IP server dan port-nya, contoh \"127.0.0.1:6379\", bukan {Shorten(value)}", fallback);
    }

    public string Text(string key, string fallback, int maxLength)
    {
        if (!TryGet(key, out var value))
            return fallback;

        return value.ValueKind == JsonValueKind.String && value.GetString()!.Length <= maxLength
            ? value.GetString()!
            : Reject(key, $"harus berupa tulisan di dalam tanda kutip, paling panjang {maxLength} huruf", fallback);
    }

    // buat awalan kunci dan nama pengguna
    public string Name(string key, string fallback, int minLength)
    {
        if (!TryGet(key, out var value))
            return fallback;

        return value.ValueKind == JsonValueKind.String && value.GetString() is { } text && text.Length >= minLength && SimpleName().IsMatch(text)
            ? text
            : Reject(key, $"hanya boleh huruf, angka, titik, garis, dan garis bawah, paling panjang 40, bukan {Shorten(value)}", fallback);
    }

    public IReadOnlyList<string> FileNames(string key, int maxCount) =>
        Texts(key, [], maxCount, name => name.Trim().Length > 0 && name.IndexOfAny(InvalidDirectoryChars) < 0,
            @"harus berisi nama file seperti ""sertifikat.pfx"" atau ""C:/ssl/sertifikat.pfx""");

    public PathList Paths(string key, PathList fallback, int maxCount) =>
        new(Texts(key, fallback.Paths, maxCount, path => UrlPath().IsMatch(path), PathRequirement));

    public string Path(string key)
    {
        if (TryGet(key, out var value) && value.ValueKind == JsonValueKind.String && UrlPath().IsMatch(value.GetString()!))
            return value.GetString()!;

        return Reject(key, PathRequirement, "/");
    }

    public UserAgentList UserAgents(string key, int maxCount) => new(
        Texts(key, [], maxCount, text => text.Trim().Length > 0,
            $"harus berisi potongan nama seperti \"sqlmap\", atau \"{UserAgentList.Missing}\" untuk yang tidak mengirim User-Agent"));

    public IReadOnlyDictionary<string, T> PathChoices<T>(string key, int maxCount, IReadOnlyDictionary<string, T> choices)
    {
        var result = new Dictionary<string, T>();
        foreach (var (path, value) in Members(key, maxCount, "\"/cache/\": \"allow\""))
        {
            if (!UrlPath().IsMatch(path))
                Reject($"{key}.{path}", PathRequirement);
            else if (value.ValueKind != JsonValueKind.String || !choices.TryGetValue(value.GetString()!, out var choice))
                Reject($"{key}.{path}", $"pilihannya {Quote(choices.Keys)}, bukan {Shorten(value)}");
            else
                result[path] = choice;
        }

        return result;
    }

    public IReadOnlyDictionary<string, string> Users(string key, int maxCount)
    {
        var result = new Dictionary<string, string>();
        foreach (var (name, value) in Members(key, maxCount, "\"budi\": \"pbkdf2-sha256$...\""))
        {
            // titik dua dipakai browser buat misahin nama dan password
            if (name.Length == 0 || name.Contains(':'))
                Reject(key, "nama tidak boleh kosong atau berisi titik dua");
            else if (value.ValueKind != JsonValueKind.String || !PasswordHash.TryParse(value.GetString()!, out _))
                Reject($"{key}.{name}", "harus berisi hash, bukan password biasa. Buat dengan GTPS-GUARD.exe --password");
            else
                result[name] = value.GetString()!;
        }

        if (result.Count == 0 && !problems.Any(p => p.Location.StartsWith(LocationOf(key), StringComparison.Ordinal)))
            Reject(key, "isi minimal satu nama, kalau kosong halamannya tidak bisa dibuka siapa pun");
        return result;
    }

    public IReadOnlyList<T> List<T>(string key, int maxCount, Func<ConfigSection, T> read)
    {
        if (!TryGet(key, out var value))
            return [];

        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > maxCount)
            return Reject<IReadOnlyList<T>>(key, $"harus berupa daftar di dalam [ dan ], paling banyak {maxCount} isi", []);

        var items = new List<T>();
        foreach (var item in value.EnumerateArray())
        {
            var location = $"{key}[{items.Count + 1}]";
            if (item.ValueKind != JsonValueKind.Object)
                return Reject<IReadOnlyList<T>>(location, "harus berupa kelompok pengaturan yang diapit { dan }", []);

            var section = new ConfigSection(item, LocationOf(location), problems);
            items.Add(read(section));
            section.RejectUnknownKeys();
        }

        return items;
    }

    public IReadOnlyList<int> Ports(
        string key, IReadOnlyList<int> fallback, int maxCount, IReadOnlySet<int> rdpPorts, int minCount = 1)
    {
        var ports = TryGet(key, out var value) ? ReadPorts(key, value, fallback, minCount, maxCount) : fallback;

        foreach (var port in ports.Where(rdpPorts.Contains))
            Reject(key, $"port {port} dipakai Remote Desktop (RDP) dan tidak boleh disaring");

        return ports;
    }

    public IReadOnlyList<int> RisingIntegers(string key, IReadOnlyList<int> fallback, int maxCount, int max)
    {
        if (!TryGet(key, out var value))
            return fallback;

        var numbers = new List<int>();
        foreach (var item in value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Take(maxCount + 1) : [])
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var number) || number < 1 || number > max)
                return Reject(key, $"isinya harus bilangan bulat dari 1 sampai {max}, bukan {Shorten(item)}", fallback);

            if (numbers.Count > 0 && number <= numbers[^1])
                return Reject(key, $"harus makin besar, tapi {number} ada setelah {numbers[^1]}", fallback);

            numbers.Add(number);
        }

        return numbers.Count >= 1 && numbers.Count <= maxCount
            ? numbers
            : Reject(key, $"harus berupa daftar 1 sampai {maxCount} angka, contoh [{string.Join(", ", fallback)}]", fallback);
    }

    public IReadOnlyList<AddressRange> Addresses(string key, int maxCount, bool isBlocking)
    {
        if (!TryGet(key, out var value))
            return [];

        if (value.ValueKind != JsonValueKind.Array)
            return Reject<IReadOnlyList<AddressRange>>(key, "harus berupa daftar alamat, contoh [\"203.0.113.7\"]", []);

        if (value.GetArrayLength() > maxCount)
            return Reject<IReadOnlyList<AddressRange>>(key, $"paling banyak {maxCount} alamat", []);

        var ranges = new List<AddressRange>();
        var mistakes = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (TryReadAddress(item, isBlocking, out var range, out var problem))
                ranges.Add(range);
            else if (++mistakes <= MostProblemsPerList)
                Reject(key, problem);
        }

        if (mistakes > MostProblemsPerList)
            Reject(key, $"masih ada {mistakes - MostProblemsPerList} alamat lain yang salah");

        return ranges;
    }

    private static bool TryReadAddress(JsonElement item, bool isBlocking, out AddressRange range, out string problem)
    {
        range = default;
        problem = $"alamat harus ditulis di dalam tanda kutip, bukan {Shorten(item)}";
        if (item.ValueKind != JsonValueKind.String || !AddressRange.TryParse(item.GetString()!, out range, out problem))
            return false;

        if (range.IsTooWideToBlock)
            problem = $"{range} terlalu lebar, paling lebar /8 untuk IPv4 dan /16 untuk IPv6";
        else if (isBlocking && range.IsThisComputer)
            problem = $"{range} adalah komputer ini sendiri, jadi tidak bisa diblokir";
        return problem.Length == 0;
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

    private IEnumerable<(string Name, JsonElement Value)> Members(string key, int maxCount, string example)
    {
        if (!TryGet(key, out var value))
            return [];

        if (value.ValueKind == JsonValueKind.Object && value.GetPropertyCount() <= maxCount)
            return value.EnumerateObject().Select(member => (member.Name, member.Value));

        Reject(key, $"harus ditulis seperti {{ {example} }}, paling banyak {maxCount} isi");
        return [];
    }

    private IReadOnlyList<string> Texts(
        string key, IReadOnlyList<string> fallback, int maxCount, Func<string, bool> isGood, string requirement)
    {
        if (!TryGet(key, out var value))
            return fallback;

        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > maxCount)
            return Reject(key, $"harus berupa daftar di dalam [ dan ], paling banyak {maxCount} isi", fallback);

        var texts = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || !isGood(item.GetString()!))
                return Reject(key, $"{requirement}, bukan {Shorten(item)}", fallback);

            texts.Add(item.GetString()!);
        }

        return texts;
    }

    private IReadOnlyList<int> ReadPorts(
        string key, JsonElement value, IReadOnlyList<int> fallback, int minCount, int maxCount)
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

        return ports.Count >= minCount && ports.Count <= maxCount
            ? ports
            : Reject(key, $"harus berisi {minCount} sampai {maxCount} port", fallback);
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

    [GeneratedRegex(@"\A(?<host>[A-Za-z0-9.-]+|\[[0-9A-Fa-f:]+\]):(?<port>[0-9]{1,5})\z")]
    private static partial Regex ServerAddress();

    [GeneratedRegex(@"\A[A-Za-z0-9._-]{0,40}\z")]
    private static partial Regex SimpleName();

    [GeneratedRegex(@"\A/[^\s?#*\\]*\z")]
    private static partial Regex UrlPath();

    private static string Shorten(JsonElement value)
    {
        var text = value.GetRawText();
        return text.Length <= 40 ? text : text[..40] + "...";
    }
}
