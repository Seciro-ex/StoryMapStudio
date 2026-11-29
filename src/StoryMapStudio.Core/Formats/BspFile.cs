using System.IO.Compression;
using System.Text;

namespace StoryMapStudio.Core.Formats;

/// <summary>Чтение скомпилированной карты Source (VBSP, версии 19–21).</summary>
public sealed class BspFile
{
    public const int LumpEntities = 0;
    public const int LumpGameLump = 35;
    public const int LumpPakfile = 40;
    public const int LumpTexdataStringData = 43;
    public const int LumpTexdataStringTable = 44;

    public readonly record struct Lump(int Offset, int Length, int Version, int FourCC);

    public string Path { get; }
    public int Version { get; }
    public int MapRevision { get; }
    public Lump[] Lumps { get; } = new Lump[64];

    private BspFile(string path, int version, int revision)
    {
        Path = path;
        Version = version;
        MapRevision = revision;
    }

    public static BspFile Open(string path)
    {
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);
        var ident = Encoding.ASCII.GetString(br.ReadBytes(4));
        if (ident != "VBSP")
            throw new InvalidDataException(path + L.T(": это не карта Source (сигнатура '", ": not a Source map (signature '") + ident + "')");
        int version = br.ReadInt32();
        var lumps = new Lump[64];
        for (int i = 0; i < 64; i++)
            lumps[i] = new Lump(br.ReadInt32(), br.ReadInt32(), br.ReadInt32(), br.ReadInt32());
        int revision = br.ReadInt32();
        var bsp = new BspFile(path, version, revision);
        lumps.CopyTo(bsp.Lumps, 0);
        return bsp;
    }

    public byte[] ReadLump(int index)
    {
        var l = Lumps[index];
        if (l.Length <= 0) return Array.Empty<byte>();
        if (l.FourCC != 0)
            throw new NotSupportedException(L.T($"Ламп {index} сжат LZMA — такие карты пока не поддерживаются.", $"Lump {index} is LZMA-compressed — such maps are not supported yet."));
        using var fs = File.OpenRead(Path);
        fs.Position = l.Offset;
        var buf = new byte[l.Length];
        fs.ReadExactly(buf);
        return buf;
    }

    /// <summary>Текст лампа сущностей.</summary>
    public string ReadEntityText()
    {
        var data = ReadLump(LumpEntities);
        int len = Array.IndexOf(data, (byte)0);
        return Encoding.UTF8.GetString(data, 0, len < 0 ? data.Length : len);
    }

    /// <summary>Сущности карты: каждый блок { "key" "value" ... }. Ключи вида OnTrigger могут повторяться.</summary>
    public List<KvNode> ReadEntities() => KeyValues.Parse(ReadEntityText()).Children.Where(c => c.IsBlock).ToList();

    /// <summary>Имена материалов, которые использует геометрия (браши, оверлеи, дисплейсменты).</summary>
    public List<string> ReadTexdataStrings()
    {
        var data = ReadLump(LumpTexdataStringData);
        var table = ReadLump(LumpTexdataStringTable);
        var result = new List<string>(table.Length / 4);
        for (int i = 0; i + 4 <= table.Length; i += 4)
        {
            int ofs = BitConverter.ToInt32(table, i);
            if (ofs < 0 || ofs >= data.Length) continue;
            int end = Array.IndexOf(data, (byte)0, ofs);
            if (end < 0) end = data.Length;
            result.Add(Encoding.ASCII.GetString(data, ofs, end - ofs));
        }
        return result;
    }

    /// <summary>Модели статических пропов (prop_static) из game lump "sprp".</summary>
    public List<string> ReadStaticPropModels()
    {
        var result = new List<string>();
        var gl = Lumps[LumpGameLump];
        if (gl.Length <= 0) return result;
        using var fs = File.OpenRead(Path);
        using var br = new BinaryReader(fs);
        fs.Position = gl.Offset;
        int count = br.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            int id = br.ReadInt32();
            ushort flags = br.ReadUInt16();
            br.ReadUInt16(); // version
            int ofs = br.ReadInt32();
            br.ReadInt32(); // length
            if (id != 0x73707270) continue; // 'sprp'
            if ((flags & 1) != 0)
                throw new NotSupportedException("Game lump sprp сжат — такие карты пока не поддерживаются.");
            long back = fs.Position;
            fs.Position = ofs;
            int dict = br.ReadInt32();
            for (int d = 0; d < dict; d++)
            {
                var name = br.ReadBytes(128);
                int z = Array.IndexOf(name, (byte)0);
                result.Add(Encoding.ASCII.GetString(name, 0, z < 0 ? 128 : z));
            }
            fs.Position = back;
        }
        return result;
    }

    /// <summary>Содержимое встроенного pakfile (zip внутри карты).</summary>
    public ZipArchive OpenPakfile()
    {
        var data = ReadLump(LumpPakfile);
        return new ZipArchive(new MemoryStream(data, writable: false), ZipArchiveMode.Read);
    }

    public List<string> ListPakfile()
    {
        if (Lumps[LumpPakfile].Length <= 0) return new();
        using var zip = OpenPakfile();
        return zip.Entries.Where(e => e.Length > 0 || !e.FullName.EndsWith('/'))
            .Select(e => e.FullName.Replace('\\', '/')).ToList();
    }

    /// <summary>Распаковывает pakfile в папку. Возвращает число файлов.</summary>
    public int ExtractPakfile(string outDir, Action<string>? log = null)
    {
        if (Lumps[LumpPakfile].Length <= 0) return 0;
        using var zip = OpenPakfile();
        int n = 0;
        var root = System.IO.Path.GetFullPath(outDir);
        foreach (var e in zip.Entries)
        {
            if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) continue;
            var dest = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, e.FullName.Replace('\\', '/')));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                log?.Invoke($"  пропущен подозрительный путь: {e.FullName}");
                continue;
            }
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest)!);
            e.ExtractToFile(dest, overwrite: true);
            n++;
        }
        return n;
    }
}
