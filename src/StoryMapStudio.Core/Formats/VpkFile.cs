using System.Text;

namespace StoryMapStudio.Core.Formats;

/// <summary>Чтение VPK-архивов (v1/v2) по *_dir.vpk.</summary>
public sealed class VpkFile
{
    public sealed record Entry(string Path, ushort ArchiveIndex, uint Offset, uint Length, byte[] Preload);

    public string DirPath { get; }
    public Dictionary<string, Entry> Entries { get; } = new(StringComparer.OrdinalIgnoreCase);
    private long _dataStart;

    private VpkFile(string path) => DirPath = path;

    public static VpkFile Open(string dirPath)
    {
        var vpk = new VpkFile(dirPath);
        using var fs = File.OpenRead(dirPath);
        using var br = new BinaryReader(fs);
        uint sig = br.ReadUInt32();
        if (sig != 0x55aa1234) throw new InvalidDataException($"{dirPath}: это не VPK");
        uint version = br.ReadUInt32();
        uint treeSize = br.ReadUInt32();
        if (version == 2) br.ReadBytes(16);
        else if (version != 1) throw new NotSupportedException($"VPK версии {version} не поддерживается");
        long treeStart = fs.Position;
        vpk._dataStart = treeStart + treeSize;

        while (true)
        {
            var ext = ReadCString(br);
            if (ext.Length == 0) break;
            while (true)
            {
                var dir = ReadCString(br);
                if (dir.Length == 0) break;
                while (true)
                {
                    var file = ReadCString(br);
                    if (file.Length == 0) break;
                    br.ReadUInt32(); // crc
                    ushort preloadLen = br.ReadUInt16();
                    ushort archive = br.ReadUInt16();
                    uint offset = br.ReadUInt32();
                    uint length = br.ReadUInt32();
                    br.ReadUInt16(); // terminator 0xffff
                    var preload = preloadLen > 0 ? br.ReadBytes(preloadLen) : Array.Empty<byte>();
                    var full = (dir == " " ? "" : dir + "/") + file + (ext == " " ? "" : "." + ext);
                    vpk.Entries[full.ToLowerInvariant()] = new Entry(full, archive, offset, length, preload);
                }
            }
        }
        return vpk;
    }

    public bool Contains(string path) => Entries.ContainsKey(Normalize(path));

    public byte[] Read(string path)
    {
        var e = Entries[Normalize(path)];
        var result = new byte[e.Preload.Length + e.Length];
        e.Preload.CopyTo(result, 0);
        if (e.Length > 0)
        {
            string archivePath;
            long offset;
            if (e.ArchiveIndex == 0x7fff)
            {
                archivePath = DirPath;
                offset = _dataStart + e.Offset;
            }
            else
            {
                archivePath = DirPath[..^"_dir.vpk".Length] + $"_{e.ArchiveIndex:D3}.vpk";
                offset = e.Offset;
            }
            using var fs = File.OpenRead(archivePath);
            fs.Position = offset;
            fs.ReadExactly(result, e.Preload.Length, (int)e.Length);
        }
        return result;
    }

    public static string Normalize(string p) => p.Replace('\\', '/').TrimStart('/').ToLowerInvariant();

    private static string ReadCString(BinaryReader br)
    {
        var sb = new StringBuilder();
        byte b;
        while ((b = br.ReadByte()) != 0) sb.Append((char)b);
        return sb.ToString();
    }
}
