using System.Text;

namespace StoryMapStudio.Core.Formats;

/// <summary>Чтение аддонов Garry's Mod (.gma).</summary>
public sealed class GmaFile
{
    public sealed record Entry(string Path, long Size, uint Crc, long DataOffset);

    public string FilePath { get; }
    public byte FormatVersion { get; private set; }
    public string Name { get; private set; } = "";
    public string Description { get; private set; } = "";
    public string Author { get; private set; } = "";
    public List<Entry> Entries { get; } = new();

    private GmaFile(string path) => FilePath = path;

    public static GmaFile Open(string path)
    {
        var gma = new GmaFile(path);
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);
        if (Encoding.ASCII.GetString(br.ReadBytes(4)) != "GMAD")
            throw new InvalidDataException($"{path}: это не .gma");
        gma.FormatVersion = br.ReadByte();
        br.ReadUInt64(); // steamid
        br.ReadUInt64(); // timestamp
        if (gma.FormatVersion > 1)
            while (ReadCString(br).Length > 0) { } // список required content
        gma.Name = ReadCString(br);
        gma.Description = ReadCString(br);
        gma.Author = ReadCString(br);
        br.ReadInt32(); // addon version

        var tmp = new List<(string path, long size, uint crc)>();
        while (true)
        {
            uint num = br.ReadUInt32();
            if (num == 0) break;
            var name = ReadCString(br);
            long size = br.ReadInt64();
            uint crc = br.ReadUInt32();
            tmp.Add((name, size, crc));
        }
        long offset = fs.Position;
        foreach (var (p, size, crc) in tmp)
        {
            gma.Entries.Add(new Entry(p.Replace('\\', '/'), size, crc, offset));
            offset += size;
        }
        return gma;
    }

    /// <summary>Заголовок аддона из JSON-описания (gmad кладёт туда {"description":..., "type":...}).</summary>
    public string Title => Name;

    public void ExtractAll(string outDir, Action<string>? log = null)
    {
        var root = Path.GetFullPath(outDir);
        using var fs = File.OpenRead(FilePath);
        var buffer = new byte[1 << 16];
        foreach (var e in Entries)
        {
            var dest = Path.GetFullPath(Path.Combine(root, e.Path));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                log?.Invoke($"  пропущен подозрительный путь: {e.Path}");
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            fs.Position = e.DataOffset;
            using var outFs = File.Create(dest);
            long left = e.Size;
            while (left > 0)
            {
                int r = fs.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                if (r <= 0) throw new EndOfStreamException($"{FilePath}: файл обрезан");
                outFs.Write(buffer, 0, r);
                left -= r;
            }
        }
    }

    private static string ReadCString(BinaryReader br)
    {
        var bytes = new List<byte>();
        byte b;
        while ((b = br.ReadByte()) != 0) bytes.Add(b);
        return Encoding.UTF8.GetString(bytes.ToArray());
    }
}
