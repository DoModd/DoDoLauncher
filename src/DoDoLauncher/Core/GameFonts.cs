using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;

namespace DoDoLauncher.Core;

/// <summary>A font choice in the translation app's config: "stock", "bundled" (Id) or "file" (Path).</summary>
public sealed record FontChoice(string Label, string Kind, string? Id = null, string? Path = null)
{
    public static readonly FontChoice Stock = new(Loc.T("Font gốc của game"), "stock");

    public JsonObject ToJson()
    {
        var json = new JsonObject { ["kind"] = Kind };
        if (Kind == "bundled") json["id"] = Id;
        if (Kind == "file") json["path"] = Path;
        return json;
    }

    public static FontChoice FromJson(JsonNode? node) => node?["kind"]?.GetValue<string>() switch
    {
        "bundled" => new(node["id"]!.GetValue<string>(), "bundled", node["id"]!.GetValue<string>()),
        "file" => new(System.IO.Path.GetFileName(node["path"]!.GetValue<string>()), "file", Path: node["path"]!.GetValue<string>()),
        _ => Stock,
    };
}

public static class GameFonts
{
    /// <summary>Family name and byte length of a TrueType/OpenType font starting at the given offset.</summary>
    public static (string Family, int Length)? Inspect(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12) return null;
        var version = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (version != 0x00010000 && version != 0x4F54544F) return null;
        int tables = BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
        if (tables is < 8 or > 40 || data.Length < 12 + tables * 16) return null;

        long end = 0;
        int nameOffset = 0, nameLength = 0;
        var hasHead = false;
        for (var i = 0; i < tables; i++)
        {
            var record = data.Slice(12 + i * 16, 16);
            foreach (var c in record[..4])
                if (c is < 0x20 or > 0x7E) return null;
            long offset = BinaryPrimitives.ReadUInt32BigEndian(record[8..]);
            long length = BinaryPrimitives.ReadUInt32BigEndian(record[12..]);
            if (offset + length > data.Length) return null;
            end = Math.Max(end, offset + length);
            if (record[..4].SequenceEqual("head"u8)) hasHead = true;
            if (record[..4].SequenceEqual("name"u8)) (nameOffset, nameLength) = ((int)offset, (int)length);
        }
        if (!hasHead || nameLength < 6) return null;

        var family = FamilyName(data.Slice(nameOffset, nameLength));
        return family is null ? null : (family, (int)end);
    }

    static string? FamilyName(ReadOnlySpan<byte> name)
    {
        int count = BinaryPrimitives.ReadUInt16BigEndian(name[2..]);
        int strings = BinaryPrimitives.ReadUInt16BigEndian(name[4..]);
        string? family = null;
        for (var i = 0; i < count && 6 + (i + 1) * 12 <= name.Length; i++)
        {
            var record = name.Slice(6 + i * 12, 12);
            var platform = BinaryPrimitives.ReadUInt16BigEndian(record);
            var id = BinaryPrimitives.ReadUInt16BigEndian(record[6..]);
            int length = BinaryPrimitives.ReadUInt16BigEndian(record[8..]);
            int offset = BinaryPrimitives.ReadUInt16BigEndian(record[10..]);
            if (platform != 3 || id is not (1 or 16) || strings + offset + length > name.Length) continue;
            var value = Encoding.BigEndianUnicode.GetString(name.Slice(strings + offset, length));
            // Name 16 is the typographic family; name 1 may carry a weight suffix.
            if (id == 16) return value;
            family ??= value;
        }
        return family;
    }

    /// <summary>
    /// Writes out the game fonts embedded in the translation app. A font counts only if the app's
    /// catalogue lists it, which appears in the binary as the id followed by the family name.
    /// </summary>
    public static List<FontChoice> Extract(string toolExe, string cacheDir)
    {
        ReadOnlySpan<byte> data = File.ReadAllBytes(toolExe);
        var fonts = new Dictionary<string, FontChoice>();
        Directory.CreateDirectory(cacheDir);
        for (var at = 0; at + 12 < data.Length; at++)
        {
            if (data[at] != 0 && data[at] != (byte)'O') continue;
            if (Inspect(data[at..]) is not { } font) continue;
            var id = font.Family.ToLowerInvariant().Replace(' ', '-');
            if (!fonts.ContainsKey(id) && data.IndexOf(Encoding.UTF8.GetBytes(id + font.Family)) >= 0)
            {
                var path = System.IO.Path.Combine(cacheDir, id + (data[at] == 'O' ? ".otf" : ".ttf"));
                var bytes = data.Slice(at, font.Length).ToArray();
                if (!File.Exists(path) || new FileInfo(path).Length != bytes.Length) File.WriteAllBytes(path, bytes);
                fonts[id] = new FontChoice(font.Family, "bundled", id, path);
            }
            at += font.Length - 1;
        }
        return fonts.Values.OrderBy(f => f.Label).ToList();
    }
}
