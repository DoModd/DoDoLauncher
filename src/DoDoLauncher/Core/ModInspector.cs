using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace DoDoLauncher.Core;

/// <param name="Problems">Reasons the files cannot load as they are.</param>
/// <param name="Assets">Game asset paths the mod overrides or adds.</param>
/// <param name="Fingerprint">Equal for mods with byte-identical tables of contents, i.e. copies of each other.</param>
public sealed record ModReport(IReadOnlyList<string> Problems, IReadOnlySet<string> Assets, string Fingerprint, bool HasPanel, bool Repeated = false);

/// <summary>Reads the tables of contents of .pak and .utoc files. Never reads or changes asset data.</summary>
public static class ModInspector
{
    const uint PakMagic = 0x5A6F12E1;
    const uint None = uint.MaxValue;
    static ReadOnlySpan<byte> TocMagic => "-==--==--==--==-"u8;

    static readonly Dictionary<string, ModReport> Cache = [];

    /// <summary>Same as <see cref="Inspect"/>, reusing the result while the files are unchanged. Enabling a mod only renames it.</summary>
    public static ModReport Cached(Mod mod)
    {
        var key = string.Join('|', mod.Paks.Select(pak =>
        {
            var live = ModLibrary.IsLivePak(pak) ? pak : pak[..pak.LastIndexOf('.')];
            return live + string.Concat(new[] { pak, Path.ChangeExtension(live, ".utoc"), Path.ChangeExtension(live, ".ucas") }
                .Select(file => new FileInfo(file))
                .Select(info => info.Exists ? $":{info.Length}.{info.LastWriteTimeUtc.Ticks}" : ":-"));
        }));
        return Cache.TryGetValue(key, out var report) ? report : Cache[key] = Inspect(mod);
    }

    public static ModReport Inspect(Mod mod)
    {
        var problems = new List<string>();
        var assets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var prints = new List<string>();

        foreach (var pak in mod.Paks)
        {
            var live = ModLibrary.IsLivePak(pak) ? pak : pak[..pak.LastIndexOf('.')];
            var name = Path.GetFileName(live);
            var toc = Path.ChangeExtension(live, ".utoc");
            var cas = Path.ChangeExtension(live, ".ucas");
            try
            {
                if (File.Exists(toc) != File.Exists(cas))
                {
                    problems.Add($"{name}: thiếu file {(File.Exists(toc) ? ".ucas" : ".utoc")}");
                    continue;
                }
                var listed = ReadPak(pak, assets);
                if (File.Exists(toc))
                {
                    var bytes = File.ReadAllBytes(toc);
                    ReadToc(bytes, new FileInfo(cas).Length, assets);
                    prints.Add(Convert.ToHexString(SHA256.HashData(bytes)));
                }
                else
                {
                    // A .pak with nothing inside only exists to mount the .utoc next to it.
                    if (listed == 0) problems.Add($"{name}: thiếu .utoc và .ucas");
                    using var stream = File.OpenRead(pak);
                    prints.Add(Convert.ToHexString(SHA256.HashData(stream)));
                }
            }
            catch (Exception e) when (e is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException)
            {
                problems.Add($"{name}: {(e is InvalidDataException ? e.Message : "file hỏng hoặc không đọc được")}");
            }
        }

        prints.Sort(StringComparer.Ordinal);
        var distinct = prints.Distinct().ToList();
        return new ModReport(problems, assets, string.Join('+', distinct), assets.Any(IsPanelAsset), distinct.Count < prints.Count);
    }

    /// <summary>A widget blueprint shipped by the mod is what draws an in-game panel.</summary>
    public static bool IsPanelAsset(string path)
    {
        var file = Path.GetFileNameWithoutExtension(path);
        return file.StartsWith("WBP_", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/Mods/", StringComparison.OrdinalIgnoreCase)
            && (path.Contains("Menu", StringComparison.OrdinalIgnoreCase) || path.Contains("Panel", StringComparison.OrdinalIgnoreCase));
    }

    static int ReadPak(string path, HashSet<string> assets)
    {
        using var stream = File.OpenRead(path);
        var tail = new byte[(int)Math.Min(stream.Length, 256)];
        stream.Seek(-tail.Length, SeekOrigin.End);
        stream.ReadExactly(tail);

        var at = tail.Length - 4;
        while (at > 0 && BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(at)) != PakMagic) at--;
        if (at <= 0 || at + 24 > tail.Length) throw new InvalidDataException("không phải file pak (tải thiếu hoặc hỏng)");
        var version = BinaryPrimitives.ReadInt32LittleEndian(tail.AsSpan(at + 4));
        var encrypted = tail[at - 1] != 0;
        var offset = BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(at + 8));
        var size = BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(at + 16));
        if (offset < 0 || size < 0 || offset + size > stream.Length) throw new InvalidDataException("pak bị cắt cụt");
        // Older layouts and encrypted indexes are valid but not listed here.
        if (version < 10 || encrypted || size > 32 << 20) return -1;

        var index = Read(stream, offset, (int)size);
        var reader = new Cursor(index);
        reader.String();
        var entries = reader.Int();
        reader.Skip(8);
        if (reader.Int() != 0) reader.Skip(36);
        if (reader.Int() == 0) return -1;
        var directoryOffset = reader.Long();
        var directorySize = reader.Long();
        if (directoryOffset < 0 || directorySize < 0 || directorySize > 32 << 20 || directoryOffset + directorySize > stream.Length)
            throw new InvalidDataException("mục lục pak sai");

        var directory = new Cursor(Read(stream, directoryOffset, (int)directorySize));
        for (var d = directory.Count(8); d > 0; d--)
        {
            var folder = directory.String();
            for (var f = directory.Count(8); f > 0; f--)
            {
                assets.Add((folder + directory.String()).TrimStart('/'));
                directory.Skip(4);
            }
        }
        return entries;
    }

    static void ReadToc(byte[] toc, long casLength, HashSet<string> assets)
    {
        if (toc.Length < 144 || !toc.AsSpan(0, 16).SequenceEqual(TocMagic)) throw new InvalidDataException("file .utoc hỏng");
        int Field(int at) => BinaryPrimitives.ReadInt32LittleEndian(toc.AsSpan(at));
        var version = toc[16];
        var headerSize = Field(20);
        var entryCount = Field(24);
        var blockCount = Field(28);
        var blockSize = Field(32);
        var methodCount = Field(36);
        var methodLength = Field(40);
        var directorySize = Field(48);
        var partitions = Field(52);
        var flags = toc[80];
        var seeds = version >= 4 ? Field(84) : 0;
        var overflow = version >= 5 ? Field(96) : 0;
        if (headerSize != 144 || blockSize != 12 || entryCount < 0 || blockCount < 0 || directorySize < 0
            || methodCount < 0 || methodLength < 0 || seeds < 0 || overflow < 0)
            throw new InvalidDataException(".utoc có định dạng lạ");

        var blocks = 144 + entryCount * 22L + (seeds + overflow) * 4L;
        var at = blocks + blockCount * 12L + (long)methodCount * methodLength;
        if (at > toc.Length) throw new InvalidDataException(".utoc bị cắt cụt");

        // Every compressed block has to lie inside the .ucas, which catches half-downloaded containers.
        if (partitions <= 1)
            for (var i = 0; i < blockCount; i++)
            {
                var entry = toc.AsSpan((int)(blocks + i * 12L), 12);
                var start = (long)(BinaryPrimitives.ReadUInt64LittleEndian(entry) & 0xFF_FFFF_FFFF);
                var length = entry[5] | entry[6] << 8 | entry[7] << 16;
                if (start + length > casLength) throw new InvalidDataException(".ucas bị thiếu dữ liệu");
            }

        const byte Encrypted = 2, Signed = 4, Indexed = 8;
        if ((flags & Indexed) == 0 || (flags & Encrypted) != 0 || directorySize == 0) return;
        if ((flags & Signed) != 0)
        {
            if (at + 4 > toc.Length) throw new InvalidDataException(".utoc bị cắt cụt");
            at += 4 + 2L * Field((int)at) + blockCount * 20L;
        }
        if (at < 0 || at + directorySize > toc.Length) throw new InvalidDataException(".utoc bị cắt cụt");
        ReadDirectoryIndex(new Cursor(toc.AsSpan((int)at, directorySize).ToArray()), assets);
    }

    static void ReadDirectoryIndex(Cursor reader, HashSet<string> assets)
    {
        var mount = reader.String();
        var folders = new (uint Name, uint Child, uint Sibling, uint File)[reader.Count(16)];
        for (var i = 0; i < folders.Length; i++) folders[i] = (reader.UInt(), reader.UInt(), reader.UInt(), reader.UInt());
        var files = new (uint Name, uint Next)[reader.Count(12)];
        for (var i = 0; i < files.Length; i++)
        {
            files[i] = (reader.UInt(), reader.UInt());
            reader.Skip(4);
        }
        var names = new string[reader.Count(4)];
        for (var i = 0; i < names.Length; i++) names[i] = reader.String();

        string Name(uint i) => i == None ? "" : i < names.Length ? names[i] : throw new InvalidDataException("mục lục .utoc sai");
        var prefix = mount.Replace("../", "");
        var pending = new Stack<(uint Folder, string Path)>();
        if (folders.Length > 0) pending.Push((0, prefix));
        var steps = 0;
        while (pending.TryPop(out var item))
        {
            if (item.Folder >= folders.Length || ++steps > folders.Length) throw new InvalidDataException("mục lục .utoc sai");
            var folder = folders[item.Folder];
            var seen = 0;
            for (var file = folder.File; file != None; file = files[file].Next)
            {
                if (file >= files.Length || ++seen > files.Length) throw new InvalidDataException("mục lục .utoc sai");
                assets.Add(item.Path + Name(files[file].Name));
            }
            var children = 0;
            for (var child = folder.Child; child != None; child = folders[child].Sibling)
            {
                if (child >= folders.Length || ++children > folders.Length) throw new InvalidDataException("mục lục .utoc sai");
                pending.Push((child, item.Path + Name(folders[child].Name) + "/"));
            }
        }
    }

    static byte[] Read(Stream stream, long offset, int size)
    {
        var bytes = new byte[size];
        stream.Seek(offset, SeekOrigin.Begin);
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Bounds-checked little-endian reader for Unreal serialised tables.</summary>
    sealed class Cursor(byte[] data)
    {
        int _at;

        ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || count > data.Length - _at) throw new InvalidDataException("mục lục bị cắt cụt");
            _at += count;
            return data.AsSpan(_at - count, count);
        }

        public void Skip(int count) => Take(count);
        public int Int() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        public uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
        public long Long() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));

        /// <summary>An array length that could actually fit in what is left.</summary>
        public int Count(int minimumItemSize)
        {
            var count = Int();
            return count >= 0 && count <= (data.Length - _at) / minimumItemSize
                ? count
                : throw new InvalidDataException("mục lục sai");
        }

        // FString: positive length is UTF-8/ASCII, negative is UTF-16; both include the terminator.
        public string String()
        {
            var length = Int();
            if (length == 0) return "";
            if (length is > 65536 or < -65536) throw new InvalidDataException("mục lục sai");
            var bytes = Take(length > 0 ? length : -length * 2);
            return (length > 0 ? Encoding.UTF8.GetString(bytes) : Encoding.Unicode.GetString(bytes)).TrimEnd('\0');
        }
    }
}
