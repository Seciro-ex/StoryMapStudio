using System.Text;
using System.Text.RegularExpressions;
using StoryMapStudio.Core.Formats;

namespace StoryMapStudio.Core.Textures;

public enum MaterialKind
{
    /// <summary>Стены, полы — LightmappedGeneric.</summary>
    Brush,
    /// <summary>Для моделей — VertexLitGeneric.</summary>
    Model,
    /// <summary>Декаль или оверлей (надписи, грязь, плакаты) — LightmappedGeneric + $decal.</summary>
    Decal,
    /// <summary>Не освещается: экраны, светящиеся вывески — UnlitGeneric.</summary>
    Unlit,
}

public enum AlphaMode { None, AlphaTest, Translucent }

public sealed class TextureOptions
{
    /// <summary>Путь материала без materials/ и расширения, например «mymap/walls/brick01».</summary>
    public required string Name { get; init; }
    public required Bgra Image { get; init; }
    public Bgra? NormalMap { get; init; }
    public MaterialKind Kind { get; init; } = MaterialKind.Brush;
    public AlphaMode Alpha { get; init; } = AlphaMode.None;
    public string SurfaceProp { get; init; } = "default";
    /// <summary>Максимальная сторона; размер приводится к степени двойки.</summary>
    public int MaxSize { get; init; } = 1024;
    /// <summary>Без сжатия (BGRA8888) — лучше качество, в 4–8 раз больше размер.</summary>
    public bool Uncompressed { get; init; }
    /// <summary>Не повторять текстуру по краям (декали, плакаты).</summary>
    public bool Clamp { get; init; }
    /// <summary>Корень контента: файлы лягут в &lt;корень&gt;/materials/…</summary>
    public required string OutputRoot { get; init; }
}

public sealed record TextureResult(string VmtPath, string VtfPath, string? NormalPath, int Width, int Height, VtfFormat Format,
    long Bytes, string HammerName);

/// <summary>Создание своих текстур: картинка → VTF (+ карта нормалей) + VMT, готово для Hammer и упаковки в карту.</summary>
public static class TextureMaker
{
    public static readonly string[] SurfaceProps =
    {
        "default", "concrete", "brick", "plaster", "tile", "metal", "metalpanel", "metalgrate", "wood", "wood_panel",
        "wood_crate", "dirt", "grass", "gravel", "sand", "mud", "snow", "glass", "carpet", "cloth", "rubber", "plastic",
        "paper", "porcelain", "rock", "water", "flesh",
    };

    public static string Validate(string name)
    {
        name = name.Replace('\\', '/').Trim().Trim('/');
        if (name.StartsWith("materials/", StringComparison.OrdinalIgnoreCase)) name = name["materials/".Length..];
        if (name.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        if (!Regex.IsMatch(name, "^[a-z0-9_\\-]+(/[a-z0-9_\\-]+)+$"))
            throw new FormatException(L.T(
                "Имя материала: латиница в нижнем регистре, цифры, _ и -, с папкой. Например: mymap/walls/brick01",
                "Material name: lowercase latin letters, digits, _ and -, with a folder. Example: mymap/walls/brick01"));
        return name;
    }

    public static TextureResult Create(TextureOptions o)
    {
        var name = Validate(o.Name);
        using var op = AppLog.Begin("textures", L.T("Создание текстуры", "Creating texture"), name);

        int w = Bgra.NearestPow2(o.Image.Width, o.MaxSize), h = Bgra.NearestPow2(o.Image.Height, o.MaxSize);
        var img = o.Image.Resize(w, h);
        if (w != o.Image.Width || h != o.Image.Height)
            AppLog.Info("textures", L.T($"Размер {o.Image.Width}×{o.Image.Height} → {w}×{h} (движку нужны степени двойки)",
                $"Size {o.Image.Width}×{o.Image.Height} → {w}×{h} (the engine needs powers of two)"));

        bool alpha = o.Alpha != AlphaMode.None && img.HasAlpha();
        if (o.Alpha != AlphaMode.None && !alpha)
            AppLog.Warn("textures", L.T("У картинки нет прозрачности — прозрачность в материале не включена",
                "The image has no transparency — transparency is not enabled in the material"));
        var format = o.Uncompressed ? (alpha ? VtfFormat.BGRA8888 : VtfFormat.BGR888) : alpha ? VtfFormat.DXT5 : VtfFormat.DXT1;
        var flags = VtfFlags.None;
        if (o.Clamp || o.Kind == MaterialKind.Decal) flags |= VtfFlags.ClampS | VtfFlags.ClampT;

        var matDir = Path.Combine(o.OutputRoot, "materials", Path.GetDirectoryName(name.Replace('/', Path.DirectorySeparatorChar)) ?? "");
        Directory.CreateDirectory(matDir);
        var baseName = Path.GetFileName(name);
        var vtfPath = Path.Combine(matDir, baseName + ".vtf");
        var vtf = VtfWriter.Write(img, format, flags);
        File.WriteAllBytes(vtfPath, vtf);

        string? normalPath = null;
        if (o.NormalMap is { } nm)
        {
            var n = nm.Resize(w, h);
            normalPath = Path.Combine(matDir, baseName + "_normal.vtf");
            File.WriteAllBytes(normalPath, VtfWriter.Write(n, o.Uncompressed ? VtfFormat.BGR888 : VtfFormat.DXT1, flags | VtfFlags.Normal));
        }

        var vmtPath = Path.Combine(matDir, baseName + ".vmt");
        File.WriteAllText(vmtPath, BuildVmt(name, o, alpha, normalPath is not null), new UTF8Encoding(false));
        long bytes = new FileInfo(vtfPath).Length + (normalPath is null ? 0 : new FileInfo(normalPath).Length);
        AppLog.Info("textures", L.T($"Готово: {name} ({w}×{h}, {format}, {bytes / 1024.0:F0} КБ) → {vmtPath}",
            $"Done: {name} ({w}×{h}, {format}, {bytes / 1024.0:F0} KB) → {vmtPath}"));
        return new TextureResult(vmtPath, vtfPath, normalPath, w, h, format, bytes, name);
    }

    public static string BuildVmt(string name, TextureOptions o, bool alpha, bool normal)
    {
        var shader = o.Kind switch
        {
            MaterialKind.Model => "VertexLitGeneric",
            MaterialKind.Unlit => "UnlitGeneric",
            _ => "LightmappedGeneric",
        };
        var sb = new StringBuilder();
        sb.Append('"').Append(shader).Append("\"\n{\n");
        sb.Append($"\t\"$basetexture\" \"{name}\"\n");
        if (normal) sb.Append($"\t\"$bumpmap\" \"{name}_normal\"\n");
        if (o.Kind != MaterialKind.Unlit) sb.Append($"\t\"$surfaceprop\" \"{o.SurfaceProp}\"\n");
        if (o.Kind == MaterialKind.Decal)
        {
            sb.Append("\t\"$decal\" \"1\"\n");
            sb.Append("\t\"$decalscale\" \"0.25\"\n");
            if (!alpha) sb.Append("\t\"$translucent\" \"1\"\n");
        }
        if (alpha)
            sb.Append(o.Alpha == AlphaMode.AlphaTest ? "\t\"$alphatest\" \"1\"\n\t\"$alphatestreference\" \"0.5\"\n" : "\t\"$translucent\" \"1\"\n");
        if (o.Kind == MaterialKind.Model && normal) sb.Append("\t\"$phong\" \"1\"\n\t\"$phongboost\" \"0.5\"\n\t\"$phongexponent\" \"10\"\n\t\"$phongfresnelranges\" \"[0.2 0.6 1.0]\"\n");
        sb.Append("\t// Story Map Studio\n}\n");
        return sb.ToString();
    }
}
