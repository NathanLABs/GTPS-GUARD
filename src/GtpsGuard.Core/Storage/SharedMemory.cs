using System.Security.Cryptography;
using System.Text.Json;
using GtpsGuard.Bans;
using GtpsGuard.Filtering;
using GtpsGuard.Net;

namespace GtpsGuard.Storage;

public interface IRemoteStore
{
    // urutannya sama dengan names, null = belum ada
    Task<IReadOnlyList<byte[]?>> ReadAsync(IReadOnlyList<string> names, CancellationToken cancellation);

    Task WriteAsync(string name, byte[] value, TimeSpan lifetime, CancellationToken cancellation);
}

public sealed record SyncResult(int Written, int Damaged);

// tiap server nyimpen semuanya di memori sendiri. yang di penyimpanan cuma titik temu,
// perubahan paling baru yang menang, dan yang ketimpa bakal ditulis lagi di putaran berikutnya
public sealed class SharedMemory(BanList bans, FlowTable flows, SharedCodec codec)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(31);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new AddressRangeJson(), new ClientAddressJson() }
    };

    private readonly string[] _names = [.. Enumerable.Range(0, SharedCodec.Pages).Select(codec.NameOf)];

    public async Task<SyncResult> SyncAsync(IRemoteStore store, CancellationToken cancellation)
    {
        var stored = await store.ReadAsync(_names, cancellation);
        var known = new byte[]?[SharedCodec.Pages];
        var damaged = 0;
        for (var page = 0; page < SharedCodec.Pages; page++)
        {
            if (stored[page] is not { } bytes)
                continue;

            if (TryRead(bytes, _names[page], out var text, out var content))
            {
                known[page] = text;
                bans.Merge(content.Bans);
                flows.MergeRegulars(content.Regulars);
            }
            else
            {
                // isinya rusak atau diutak-atik orang, nanti ditimpa pakai punya sendiri
                damaged++;
            }
        }

        var written = 0;
        var own = Export();
        for (var page = 0; page < SharedCodec.Pages; page++)
        {
            var text = JsonSerializer.SerializeToUtf8Bytes(own[page], Options);
            if (known[page] is { } before ? before.AsSpan().SequenceEqual(text) : own[page].IsEmpty && stored[page] is null)
                continue;

            await store.WriteAsync(_names[page], codec.Encode(text, _names[page]), Lifetime, cancellation);
            written++;
        }

        return new SyncResult(written, damaged);
    }

    private bool TryRead(byte[] stored, string name, out byte[] text, out Page content)
    {
        try
        {
            text = codec.Decode(stored, name);
            content = JsonSerializer.Deserialize<Page>(text, Options)!;
            return content is { Bans: not null, Regulars: not null };
        }
        catch (Exception error) when (error is CryptographicException or InvalidDataException or JsonException)
        {
            (text, content) = ([], Page.Empty);
            return false;
        }
    }

    private Page[] Export()
    {
        var bansByPage = bans.Export().ToLookup(ban => codec.PageOf(ban.Target.First));
        var regularsByPage = flows.ExportRegulars().ToLookup(regular => codec.PageOf(regular.Address));
        return
        [
            .. Enumerable.Range(0, SharedCodec.Pages).Select(page => new Page(
                [.. bansByPage[page].OrderBy(ban => ban.Target.First.Value).ThenBy(ban => ban.Target.Last.Value)],
                [.. regularsByPage[page].OrderBy(regular => regular.Address.Value)]))
        ];
    }

    private sealed record Page(IReadOnlyList<BanRecord> Bans, IReadOnlyList<RegularRecord> Regulars)
    {
        public static Page Empty { get; } = new([], []);

        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsEmpty => Bans.Count == 0 && Regulars.Count == 0;
    }
}
