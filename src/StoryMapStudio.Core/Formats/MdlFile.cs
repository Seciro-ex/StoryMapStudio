using System.Text;

namespace StoryMapStudio.Core.Formats;

/// <summary>Минимальное чтение заголовка studiomdl (.mdl): материалы, папки материалов, include-модели.</summary>
public sealed class MdlInfo
{
    public int Version { get; init; }
    public List<string> TextureNames { get; } = new();
    public List<string> TextureDirs { get; } = new();
    public List<string> IncludeModels { get; } = new();

    /// <summary>Кандидаты путей .vmt: для каждой текстуры — по каждой папке $cdmaterials.</summary>
    public IEnumerable<string> MaterialCandidates()
    {
        var dirs = TextureDirs.Count > 0 ? TextureDirs : new List<string> { "" };
        foreach (var tex in TextureNames)
            foreach (var dir in dirs)
                yield return "materials/" + (dir + tex).Replace('\\', '/').TrimStart('/') + ".vmt";
    }

    public static MdlInfo Read(byte[] data)
    {
        if (data.Length < 408 || Encoding.ASCII.GetString(data, 0, 4) != "IDST")
            throw new InvalidDataException("это не .mdl");
        int I(int ofs) => BitConverter.ToInt32(data, ofs);
        var info = new MdlInfo { Version = I(4) };

        int texCount = I(204), texOfs = I(208);
        for (int i = 0; i < texCount && i < 4096; i++)
        {
            int baseOfs = texOfs + i * 64;
            if (baseOfs + 4 > data.Length) break;
            info.TextureNames.Add(CStr(data, baseOfs + I(baseOfs)));
        }

        int dirCount = I(212), dirOfs = I(216);
        for (int i = 0; i < dirCount && i < 256; i++)
        {
            int p = dirOfs + i * 4;
            if (p + 4 > data.Length) break;
            info.TextureDirs.Add(CStr(data, I(p)));
        }

        int incCount = I(336), incOfs = I(340);
        for (int i = 0; i < incCount && i < 256; i++)
        {
            int baseOfs = incOfs + i * 8;
            if (baseOfs + 8 > data.Length) break;
            var name = CStr(data, baseOfs + I(baseOfs + 4));
            if (name.Length > 0) info.IncludeModels.Add(name);
        }
        return info;
    }

    private static string CStr(byte[] data, int ofs)
    {
        if (ofs < 0 || ofs >= data.Length) return "";
        int end = Array.IndexOf(data, (byte)0, ofs);
        if (end < 0) end = data.Length;
        return Encoding.ASCII.GetString(data, ofs, end - ofs);
    }
}
