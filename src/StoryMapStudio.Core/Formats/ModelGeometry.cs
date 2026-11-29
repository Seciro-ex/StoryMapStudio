using System.Text;
using StoryMapStudio.Core.Assets;

namespace StoryMapStudio.Core.Formats;

/// <summary>
/// Геометрия модели Source для предпросмотра: MDL (части тела, меши, материалы) + VVD (вершины)
/// + DX90.VTX (треугольники). Берётся LOD 0, первая модель каждой части тела, скин 0.
/// Координаты в системе Source (Z вверх).
/// </summary>
public sealed class ModelGeometry
{
    public sealed class SubMesh
    {
        /// <summary>Путь к VMT, найденный по $cdmaterials (или первый кандидат, если не найден).</summary>
        public string Material { get; init; } = "";
        public bool MaterialFound { get; init; }
        public List<float> Positions { get; } = new(); // x,y,z
        public List<float> Normals { get; } = new();
        public List<float> Uvs { get; } = new(); // u,v
        public List<int> Indices { get; } = new();
    }

    public List<SubMesh> Meshes { get; } = new();
    public (float x, float y, float z) Min { get; private set; }
    public (float x, float y, float z) Max { get; private set; }
    public int Triangles => Meshes.Sum(m => m.Indices.Count / 3);
    public int Vertices => Meshes.Sum(m => m.Positions.Count / 3);

    public static ModelGeometry Load(ContentIndex idx, string mdlPath)
    {
        var stem = mdlPath[..^4];
        var mdl = idx.ReadBytes(mdlPath) ?? throw new FileNotFoundException(mdlPath);
        var vvd = idx.ReadBytes(stem + ".vvd") ?? throw new FileNotFoundException(L.T("нет файла ", "missing ") + stem + ".vvd");
        var vtx = idx.ReadBytes(stem + ".dx90.vtx") ?? idx.ReadBytes(stem + ".vtx") ?? idx.ReadBytes(stem + ".dx80.vtx")
                  ?? throw new FileNotFoundException(L.T("нет файла ", "missing ") + stem + ".dx90.vtx");
        var info = MdlInfo.Read(mdl);
        // Заголовок группы полос: 25 байт (SDK 2013) или 33 (новые компиляторы с топологией).
        try { return Build(mdl, vvd, vtx, info, idx, 25); }
        catch (InvalidDataException) { return Build(mdl, vvd, vtx, info, idx, 33); }
    }

    private static ModelGeometry Build(byte[] mdl, byte[] vvd, byte[] vtx, MdlInfo info, ContentIndex idx, int sgSize)
    {
        int I(byte[] b, int o) => BitConverter.ToInt32(b, o);
        float F(byte[] b, int o) => BitConverter.ToSingle(b, o);

        // ---- VVD: вершины LOD 0 с учётом fixup-таблицы
        if (Encoding.ASCII.GetString(vvd, 0, 4) != "IDSV") throw new InvalidDataException("VVD");
        int numFixups = I(vvd, 48), fixupStart = I(vvd, 52), vertStart = I(vvd, 56);
        int lod0Count = I(vvd, 16);
        var vertexOrder = new List<int>(lod0Count);
        if (numFixups == 0)
            for (int i = 0; i < lod0Count; i++) vertexOrder.Add(i);
        else
            for (int f = 0; f < numFixups; f++)
            {
                int p = fixupStart + f * 12;
                int lod = I(vvd, p), src = I(vvd, p + 4), n = I(vvd, p + 8);
                if (lod >= 0) for (int k = 0; k < n; k++) vertexOrder.Add(src + k);
            }

        // ---- MDL: скины (таблица замены материалов)
        int skinRefCount = I(mdl, 220), skinTable = I(mdl, 228);
        int MaterialFor(int meshMaterial) =>
            skinRefCount > 0 && meshMaterial < skinRefCount && skinTable + meshMaterial * 2 + 2 <= mdl.Length
                ? BitConverter.ToInt16(mdl, skinTable + meshMaterial * 2)
                : meshMaterial;

        var matCache = new Dictionary<int, (string path, bool found)>();
        (string, bool) MaterialPath(int texIndex)
        {
            if (matCache.TryGetValue(texIndex, out var c)) return c;
            var name = texIndex < info.TextureNames.Count ? info.TextureNames[texIndex] : "";
            var dirs = info.TextureDirs.Count > 0 ? info.TextureDirs : new List<string> { "" };
            (string, bool) res = ("materials/" + (dirs[0] + name).Replace('\\', '/') + ".vmt", false);
            foreach (var d in dirs)
            {
                var cand = "materials/" + (d + name).Replace('\\', '/').TrimStart('/') + ".vmt";
                if (idx.Resolve(cand).Source != AssetSource.Missing) { res = (cand, true); break; }
            }
            matCache[texIndex] = res;
            return res;
        }

        var geo = new ModelGeometry();
        var byMaterial = new Dictionary<string, SubMesh>();
        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;

        // ---- VTX: части тела → модели → LOD0 → меши → группы полос
        int vtxBodyParts = I(vtx, 28), vtxBodyOfs = I(vtx, 32);
        int mdlBodyParts = I(mdl, 232), mdlBodyOfs = I(mdl, 236);
        for (int bp = 0; bp < Math.Min(vtxBodyParts, mdlBodyParts); bp++)
        {
            int mBp = mdlBodyOfs + bp * 16;
            int mModels = I(mdl, mBp + 4), mModelOfs = mBp + I(mdl, mBp + 12);
            int vBp = vtxBodyOfs + bp * 8;
            int vModels = I(vtx, vBp), vModelOfs = vBp + I(vtx, vBp + 4);
            if (mModels == 0 || vModels == 0) continue;

            // Берём первую модель части тела (вариант по умолчанию).
            int mModel = mModelOfs;
            int mMeshCount = I(mdl, mModel + 72), mMeshOfs = mModel + I(mdl, mModel + 76);
            int modelVertexBase = I(mdl, mModel + 84) / 48;
            int vModel = vModelOfs;
            int vLods = I(vtx, vModel), vLodOfs = vModel + I(vtx, vModel + 4);
            if (vLods == 0) continue;
            int vMeshCount = I(vtx, vLodOfs), vMeshOfs = vLodOfs + I(vtx, vLodOfs + 4);

            for (int m = 0; m < Math.Min(mMeshCount, vMeshCount); m++)
            {
                int mMesh = mMeshOfs + m * 116;
                int material = I(mdl, mMesh);
                int meshVertexOffset = I(mdl, mMesh + 12);
                var (matPath, found) = MaterialPath(MaterialFor(material));
                if (!byMaterial.TryGetValue(matPath, out var sub))
                {
                    sub = new SubMesh { Material = matPath, MaterialFound = found };
                    byMaterial[matPath] = sub;
                    geo.Meshes.Add(sub);
                }

                int vMesh = vMeshOfs + m * 9;
                int sgCount = I(vtx, vMesh), sgOfs = vMesh + I(vtx, vMesh + 4);
                for (int g = 0; g < sgCount; g++)
                {
                    int sg = sgOfs + g * sgSize;
                    int nVerts = I(vtx, sg), vertOfs = sg + I(vtx, sg + 4);
                    int nIdx = I(vtx, sg + 8), idxOfs = sg + I(vtx, sg + 12);
                    if (nVerts < 0 || nIdx < 0 || nIdx % 3 != 0 || vertOfs < 0 || idxOfs < 0 ||
                        vertOfs + nVerts * 9 > vtx.Length || idxOfs + nIdx * 2 > vtx.Length)
                        throw new InvalidDataException("vtx layout");
                    int baseIndex = sub.Positions.Count / 3;
                    for (int v = 0; v < nVerts; v++)
                    {
                        int orig = BitConverter.ToUInt16(vtx, vertOfs + v * 9 + 4);
                        int vi = modelVertexBase + meshVertexOffset + orig;
                        int real = vi < vertexOrder.Count ? vertexOrder[vi] : vi;
                        int p = vertStart + real * 48;
                        if (p + 48 > vvd.Length) { p = vertStart; }
                        float x = F(vvd, p + 16), y = F(vvd, p + 20), z = F(vvd, p + 24);
                        sub.Positions.Add(x); sub.Positions.Add(y); sub.Positions.Add(z);
                        sub.Normals.Add(F(vvd, p + 28)); sub.Normals.Add(F(vvd, p + 32)); sub.Normals.Add(F(vvd, p + 36));
                        sub.Uvs.Add(F(vvd, p + 40)); sub.Uvs.Add(F(vvd, p + 44));
                        minX = Math.Min(minX, x); minY = Math.Min(minY, y); minZ = Math.Min(minZ, z);
                        maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y); maxZ = Math.Max(maxZ, z);
                    }
                    for (int k = 0; k + 2 < nIdx; k += 3)
                    {
                        int a = BitConverter.ToUInt16(vtx, idxOfs + k * 2), b = BitConverter.ToUInt16(vtx, idxOfs + k * 2 + 2),
                            c = BitConverter.ToUInt16(vtx, idxOfs + k * 2 + 4);
                        if (a >= nVerts || b >= nVerts || c >= nVerts) continue;
                        sub.Indices.Add(baseIndex + a); sub.Indices.Add(baseIndex + b); sub.Indices.Add(baseIndex + c);
                    }
                }
            }
        }
        geo.Meshes.RemoveAll(s => s.Indices.Count == 0);
        if (geo.Meshes.Count == 0) throw new InvalidDataException(L.T("в модели нет треугольников", "the model has no triangles"));
        geo.Min = (minX, minY, minZ);
        geo.Max = (maxX, maxY, maxZ);
        return geo;
    }
}
