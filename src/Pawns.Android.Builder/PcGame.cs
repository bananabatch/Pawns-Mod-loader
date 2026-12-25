// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Builder;

/// <summary>
/// The game's program files from the PC version. The phone version has the same code, but turned into one library that can't
/// be patched. Only these files are fetched, straight out of the middle of the ZIP on the site.
/// </summary>
static class PcGame
{
    const string Folder = "data_RocketFoundry_windows_x86_64/";
    /// <summary>Files with less than this between them are fetched in one go, and what is between them is thrown away.</summary>
    const long WorthSkipping = 2 << 20;
    const string ListName = "files.json";

    sealed record Kept(string RuntimeVersion, Dictionary<string, uint> Files);

    /// <summary>What was kept from an earlier build of the same game version, or null. The files are checked.</summary>
    static Kept? Load(string folder)
    {
        try
        {
            var kept = JsonSerializer.Deserialize<Kept>(File.ReadAllText(Path.Combine(folder, ListName)));
            return kept is { Files.Count: > 0 } && kept.Files.All(f => Crc32.Add(0, File.ReadAllBytes(Path.Combine(folder, f.Key))) == f.Value) ? kept : null;
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return null;
        }
    }

    public static bool IsKept(string folder) => File.Exists(Path.Combine(folder, ListName));

    /// <param name="runtime">Gets Microsoft's .NET for the version the game wants; its files are not taken from the game.</param>
    public static async Task<(ZipFiles Runtime, Dictionary<string, string> Dlls)> Get(Web web, GameOffer offer, string folder, Func<string, Task<ZipFiles>> runtime, Action<long, long> progress, CancellationToken cancel)
    {
        if (Load(folder) is { } kept) return (await runtime(kept.RuntimeVersion), kept.Files.Keys.ToDictionary(n => n, n => Path.Combine(folder, n)));

        Web.RemoteFile zip = web.Open(offer.PcUrl, offer.PcBytes);
        long tailStart = Math.Max(0, zip.Size - ZipFiles.MostTail);
        byte[] tail = await zip.Read(tailStart, (int)(zip.Size - tailStart), cancel);
        var (start, size, count) = ZipFiles.FindList(tail, tailStart);
        List<ZipItem> all = ZipFiles.ReadList(await zip.Read(start, size, cancel), count);
        // Only what lies directly in the game's folder.
        List<ZipItem> items = all.Where(i => i.Name.StartsWith(Folder, StringComparison.Ordinal) && Name(i).Length > 0 && Name(i).IndexOfAny(['/', '\\', ':']) < 0).ToList();

        byte[] settings = await Small(items.SingleOrDefault(i => i.Name.EndsWith(".runtimeconfig.json", StringComparison.Ordinal)));
        byte[] parts = await Small(items.SingleOrDefault(i => i.Name.EndsWith(".deps.json", StringComparison.Ordinal)));
        string version = RuntimeVersion(settings);
        ZipFiles pack = await runtime(version);
        try
        {
            HashSet<string> notNeeded = pack.Items.Select(i => i.Name[(i.Name.LastIndexOf('/') + 1)..]).Concat(Libraries(parts)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<ZipItem> wanted = items.Where(i => i.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !notNeeded.Contains(Name(i))).OrderBy(i => i.Header).ToList();

            Directory.CreateDirectory(folder);
            var files = new Dictionary<string, uint>();
            // An earlier try may have been stopped halfway. What it got is good when its checksum is right.
            foreach (ZipItem item in wanted.Where(i => File.Exists(Path.Combine(folder, Name(i))) && Crc32.Add(0, File.ReadAllBytes(Path.Combine(folder, Name(i)))) == i.Crc).ToList())
            {
                files.Add(Name(item), item.Crc);
                wanted.Remove(item);
            }
            long done = 0, total = wanted.Sum(i => i.Packed);
            foreach (List<ZipItem> group in Groups(wanted))
            {
                await Fetch(zip, group, offer.PcBytes, (item, data) =>
                {
                    // Whether a DLL has .NET code in it is told by the file itself. The others are libraries for Windows.
                    if (!HasNetCode(data)) return;
                    string path = Path.Combine(folder, Name(item));
                    File.WriteAllBytes(path, data);
                    files.Add(Name(item), item.Crc);
                }, n => progress(done += n, total), cancel);
            }
            File.WriteAllText(Path.Combine(folder, ListName), JsonSerializer.Serialize(new Kept(version, files)));
            return (pack, files.Keys.ToDictionary(n => n, n => Path.Combine(folder, n)));
        }
        catch
        {
            pack.Dispose();
            throw;
        }

        async Task<byte[]> Small(ZipItem? item)
        {
            if (item == null || item.Size > 4 << 20) throw new InvalidDataException("the PC version has no description of its parts");
            byte[]? result = null;
            await Fetch(zip, [item], offer.PcBytes, (_, data) => result = data, _ => { }, cancel);
            return result!;
        }
    }

    static string Name(ZipItem item) => item.Name[Folder.Length..];

    static IEnumerable<List<ZipItem>> Groups(List<ZipItem> items)
    {
        List<ZipItem> group = [];
        foreach (ZipItem item in items)
        {
            if (group.Count > 0 && item.Header - (group[^1].Header + group[^1].Packed) > WorthSkipping)
            {
                yield return group;
                group = [];
            }
            group.Add(item);
        }
        if (group.Count > 0) yield return group;
    }

    /// <summary>Fetches neighbouring files with one request.</summary>
    static async Task Fetch(Web.RemoteFile zip, List<ZipItem> group, long zipSize, Action<ZipItem, byte[]> each, Action<long> progress, CancellationToken cancel)
    {
        long at = group[0].Header;
        // How long the last file's own header is isn't known yet. A name can't be longer than 64 KB, and the extra part neither.
        long end = Math.Min(zipSize, group[^1].Header + 30 + 2 * 65535 + group[^1].Packed);
        await using Stream stream = zip.Part(at, end - at);
        var buffer = new byte[1 << 17];
        foreach (ZipItem item in group)
        {
            await Skip(item.Header - at);
            var header = new byte[30];
            await stream.ReadExactlyAsync(header, cancel);
            await Skip(ZipFiles.HeaderLength(header) - 30);
            var packed = new byte[item.Packed];
            for (int have = 0; have < packed.Length;)
            {
                int n = await stream.ReadAsync(packed.AsMemory(have, Math.Min(buffer.Length, packed.Length - have)), cancel);
                if (n == 0) throw new InvalidDataException("the download ended too early");
                have += n;
                progress(n);
            }
            at = item.Header + ZipFiles.HeaderLength(header) + item.Packed;
            var plain = new MemoryStream((int)item.Size);
            ZipFiles.Walk(item, new MemoryStream(packed), piece => plain.Write(piece));
            each(item, plain.ToArray());
        }

        async Task Skip(long count)
        {
            if (count < 0) throw new InvalidDataException("the files in the ZIP overlap");
            for (; count > 0;)
            {
                int n = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, count)), cancel);
                if (n == 0) throw new InvalidDataException("the download ended too early");
                count -= n;
            }
        }
    }

    static bool HasNetCode(byte[] dll)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(dll));
            return pe.HasMetadata;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }

    static string RuntimeVersion(byte[] settings)
    {
        using JsonDocument doc = JsonDocument.Parse(settings);
        foreach (JsonElement f in doc.RootElement.GetProperty("runtimeOptions").GetProperty("includedFrameworks").EnumerateArray())
            if (f.GetProperty("name").GetString() == "Microsoft.NETCore.App") return f.GetProperty("version").GetString()!;
        throw new InvalidDataException("the PC version doesn't say which .NET it needs");
    }

    /// <summary>The files the game itself lists as libraries for Windows, so they don't have to be fetched just to look at them.</summary>
    static IEnumerable<string> Libraries(byte[] parts)
    {
        using JsonDocument doc = JsonDocument.Parse(parts);
        var names = new List<string>();
        foreach (JsonProperty target in doc.RootElement.GetProperty("targets").EnumerateObject())
            foreach (JsonProperty library in target.Value.EnumerateObject())
                if (library.Value.TryGetProperty("native", out JsonElement native))
                    names.AddRange(native.EnumerateObject().Select(f => f.Name[(f.Name.LastIndexOf('/') + 1)..]));
        return names;
    }
}
