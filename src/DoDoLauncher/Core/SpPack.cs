using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DoDoLauncher.Core;

public sealed record SpEntry(string Component, string Name, string Sha256, long Size, long Offset);

/// <summary>Toolbox's .sppack: "SPPACK01", header length, JSON index, then the files stored uncompressed.</summary>
public static class SpPack
{
    /// <summary>
    /// Unpacks the entries <paramref name="target"/> gives a path for, checking each one's SHA-256.
    /// </summary>
    public static int Extract(string pack, Func<SpEntry, string?> target)
    {
        using var stream = File.OpenRead(pack);
        var head = new byte[12];
        stream.ReadExactly(head);
        var length = BitConverter.ToUInt32(head, 8);
        if (Encoding.ASCII.GetString(head, 0, 8) != "SPPACK01" || length is 0 or > 8 * 1024 * 1024)
            throw new InvalidDataException(Loc.T("Không phải gói .sppack."));
        var header = new byte[length];
        stream.ReadExactly(header);
        var data = 12 + (long)length;

        using var json = JsonDocument.Parse(header);
        var count = 0;
        var buffer = new byte[1 << 20];
        foreach (var item in json.RootElement.GetProperty("entries").EnumerateArray())
        {
            var entry = new SpEntry(
                item.GetProperty("component").GetString()!,
                item.GetProperty("name").GetString()!,
                item.GetProperty("sha256").GetString()!,
                item.GetProperty("size").GetInt64(),
                item.GetProperty("offset").GetInt64());
            if (!IsSafe(entry.Name)) throw new InvalidDataException(Loc.T("Tên file trong gói không hợp lệ: ") + entry.Name);
            if (entry.Size < 0 || entry.Offset < 0 || entry.Offset > stream.Length - data - entry.Size)
                throw new InvalidDataException(Loc.T("Gói bị cắt cụt: ") + entry.Name);
            if (target(entry) is not { } path) continue;

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".part";
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            stream.Position = data + entry.Offset;
            using (var output = File.Create(temp))
                for (var left = entry.Size; left > 0;)
                {
                    var read = stream.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                    if (read == 0) throw new EndOfStreamException();
                    hash.AppendData(buffer, 0, read);
                    output.Write(buffer, 0, read);
                    left -= read;
                }
            if (!Convert.ToHexStringLower(hash.GetHashAndReset()).Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(temp);
                throw new InvalidDataException(Loc.T("File trong gói bị hỏng: ") + entry.Name);
            }
            File.Move(temp, path, true);
            count++;
        }
        return count;
    }

    static bool IsSafe(string name) =>
        name.Length is > 0 and <= 400 && name.IndexOfAny([':', '\\', '*', '?', '"', '<', '>', '|', '\0']) < 0
        && name.Split('/').All(part => part is not ("" or "." or ".."));
}
