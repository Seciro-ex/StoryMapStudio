using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Assets;
using StoryMapStudio.Core.Formats;

namespace StoryMapStudio.App;

/// <summary>
/// 3D-предпросмотр модели Source: текстуры из VMT/VTF, вращение мышью, масштаб колесом,
/// двойной щелчок — сброс камеры, сетка пола.
/// </summary>
public sealed class ModelViewer : Border
{
    private readonly Viewport3D _view = new() { ClipToBounds = true, IsHitTestVisible = false };
    private readonly PerspectiveCamera _camera = new() { FieldOfView = 45, NearPlaneDistance = 1, FarPlaneDistance = 100000 };
    private readonly ModelVisual3D _root = new();
    private readonly TextBlock _info = new()
    {
        Margin = new Thickness(8, 6, 8, 6), FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A)),
        VerticalAlignment = VerticalAlignment.Bottom, TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false,
    };
    private Point3D _center;
    private double _radius = 50, _yaw = 35, _pitch = 15, _distance = 120;
    private Point? _drag;
    private bool _wireframe;
    private ModelGeometry? _geo;
    private Dictionary<string, BitmapSource?> _textures = new();

    public ModelViewer()
    {
        Background = new LinearGradientBrush(Color.FromRgb(0x2C, 0x2C, 0x2C), Color.FromRgb(0x1A, 0x1A, 0x1A), 90);
        CornerRadius = new CornerRadius(4);
        ClipToBounds = true;
        _view.Camera = _camera;
        _view.Children.Add(_root);
        var grid = new Grid();
        grid.Children.Add(_view);
        grid.Children.Add(_info);
        Child = grid;
        Cursor = Cursors.SizeAll;

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { ResetCamera(); return; }
            _drag = e.GetPosition(this);
            CaptureMouse();
        };
        MouseLeftButtonUp += (_, _) => { _drag = null; ReleaseMouseCapture(); };
        MouseMove += (_, e) =>
        {
            if (_drag is not { } d) return;
            var p = e.GetPosition(this);
            _yaw -= (p.X - d.X) * 0.5;
            _pitch = Math.Clamp(_pitch + (p.Y - d.Y) * 0.5, -89, 89);
            _drag = p;
            UpdateCamera();
        };
        MouseWheel += (_, e) =>
        {
            _distance = Math.Clamp(_distance * (e.Delta > 0 ? 0.88 : 1.14), _radius * 0.3, _radius * 20);
            UpdateCamera();
            e.Handled = true;
        };
        MouseRightButtonUp += (_, _) =>
        {
            _wireframe = !_wireframe;
            if (_geo is not null) BuildScene();
        };
        ToolTip = L.T("Перетаскивание — вращать, колесо — масштаб, двойной щелчок — сброс, правая кнопка — каркас",
            "Drag to rotate, wheel to zoom, double-click to reset, right-click for wireframe");
    }

    public void Clear()
    {
        _root.Content = null;
        _geo = null;
        _info.Text = "";
    }

    /// <summary>Загружает модель в фоне (геометрия + текстуры) и показывает её.</summary>
    public async Task LoadAsync(ContentIndex idx, string mdlPath)
    {
        Clear();
        _info.Text = L.T("Загрузка модели…", "Loading model…");
        try
        {
            var (geo, tex) = await Task.Run(() =>
            {
                var g = ModelGeometry.Load(idx, mdlPath);
                var t = new Dictionary<string, BitmapSource?>();
                foreach (var m in g.Meshes) t[m.Material] = m.MaterialFound ? LoadTexture(idx, m.Material) : null;
                return (g, t);
            });
            _geo = geo;
            _textures = tex;
            BuildScene();
            ResetCamera();
            _info.Text = L.T($"{geo.Triangles:N0} треугольников • {geo.Meshes.Count} материалов • {Size(geo)}",
                $"{geo.Triangles:N0} triangles • {geo.Meshes.Count} materials • {Size(geo)}");
            AppLog.Debug("model", $"{mdlPath}: {geo.Triangles} tris, {geo.Meshes.Count} meshes");
        }
        catch (Exception e)
        {
            _info.Text = L.T("Не удалось показать модель: ", "Cannot preview the model: ") + e.Message;
            AppLog.Debug("model", $"{mdlPath}: {e}");
        }
    }

    private static string Size((float x, float y, float z) min, (float x, float y, float z) max) =>
        $"{max.x - min.x:F0}×{max.y - min.y:F0}×{max.z - min.z:F0}";

    private static string Size(ModelGeometry g) => Size(g.Min, g.Max);

    /// <summary>Текстура материала: $basetexture (с учётом patch), уменьшенная до 512.</summary>
    public static BitmapSource? LoadTexture(ContentIndex idx, string vmtPath)
    {
        try
        {
            var bytes = idx.ReadBytes(vmtPath);
            if (bytes is null) return null;
            var root = KeyValues.Parse(Encoding.UTF8.GetString(bytes));
            var shader = root.Children.FirstOrDefault(c => c.IsBlock);
            if (shader is null) return null;
            if (shader.Name.Equals("patch", StringComparison.OrdinalIgnoreCase) && shader["include"] is { } inc)
                return LoadTexture(idx, inc);
            var tex = shader.Descendants().FirstOrDefault(n => !n.IsBlock &&
                n.Name.Equals("$basetexture", StringComparison.OrdinalIgnoreCase))?.Value;
            if (string.IsNullOrEmpty(tex)) return null;
            var vtfPath = "materials/" + tex.Replace('\\', '/').TrimStart('/');
            if (!vtfPath.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase)) vtfPath += ".vtf";
            var data = idx.ReadBytes(vtfPath);
            if (data is null) return null;
            var img = VtfImage.Decode(data, 512);
            var bmp = BitmapSource.Create(img.Width, img.Height, 96, 96, PixelFormats.Bgra32, null, img.Pixels, img.Width * 4);
            bmp.Freeze();
            return bmp;
        }
        catch (Exception e)
        {
            AppLog.Debug("model", $"{vmtPath}: {e.Message}");
            return null;
        }
    }

    private void BuildScene()
    {
        if (_geo is null) return;
        _center = new Point3D((_geo.Min.x + _geo.Max.x) / 2, (_geo.Min.z + _geo.Max.z) / 2, -(_geo.Min.y + _geo.Max.y) / 2);
        _radius = Math.Max(4, Math.Sqrt(Math.Pow(_geo.Max.x - _geo.Min.x, 2) + Math.Pow(_geo.Max.y - _geo.Min.y, 2) +
                                         Math.Pow(_geo.Max.z - _geo.Min.z, 2)) / 2);
        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Color.FromRgb(0x70, 0x70, 0x70)));
        group.Children.Add(new DirectionalLight(Color.FromRgb(0xC8, 0xC8, 0xC8), new Vector3D(-0.4, -0.8, -0.5)));
        group.Children.Add(new DirectionalLight(Color.FromRgb(0x50, 0x55, 0x60), new Vector3D(0.6, 0.3, 0.7)));

        foreach (var m in _geo.Meshes)
        {
            var mesh = new MeshGeometry3D();
            // Source: X вперёд, Y влево, Z вверх → WPF: Y вверх.
            for (int i = 0; i < m.Positions.Count; i += 3)
            {
                mesh.Positions.Add(new Point3D(m.Positions[i], m.Positions[i + 2], -m.Positions[i + 1]));
                mesh.Normals.Add(new Vector3D(m.Normals[i], m.Normals[i + 2], -m.Normals[i + 1]));
            }
            for (int i = 0; i < m.Uvs.Count; i += 2) mesh.TextureCoordinates.Add(new Point(m.Uvs[i], m.Uvs[i + 1]));
            // Source рисует треугольники по часовой стрелке, WPF — против: меняем порядок.
            for (int i = 0; i < m.Indices.Count; i += 3)
            {
                mesh.TriangleIndices.Add(m.Indices[i]);
                mesh.TriangleIndices.Add(m.Indices[i + 2]);
                mesh.TriangleIndices.Add(m.Indices[i + 1]);
            }
            mesh.Freeze();

            Brush brush;
            if (_wireframe) brush = new SolidColorBrush(Color.FromArgb(0x50, 0x6A, 0xA3, 0xDC));
            else if (_textures.GetValueOrDefault(m.Material) is { } tex)
                brush = new ImageBrush(tex) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1), TileMode = TileMode.Tile };
            else
                // Нет текстуры — фиолетово-чёрная шахматка, как в игре.
                brush = new DrawingBrush(new GeometryDrawing(Brushes.Magenta, null,
                    Geometry.Parse("M0,0 H1 V1 H0Z M1,1 H2 V2 H1Z")))
                {
                    TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 0.125, 0.125), ViewportUnits = BrushMappingMode.Absolute,
                };
            brush.Freeze();
            var mat = new DiffuseMaterial(brush);
            group.Children.Add(new GeometryModel3D(mesh, mat) { BackMaterial = _wireframe ? mat : null });
        }

        // Сетка пола под моделью (по 16 юнитов).
        var floor = new MeshGeometry3D();
        double y = _geo.Min.z, size = Math.Max(64, Math.Ceiling(_radius * 2 / 16) * 16);
        for (double t = -size; t <= size + 0.1; t += 16)
        {
            AddLine(floor, new Point3D(t, y, -size), new Point3D(t, y, size), 0.35);
            AddLine(floor, new Point3D(-size, y, t), new Point3D(size, y, t), 0.35);
        }
        floor.Freeze();
        var floorMat = new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)));
        group.Children.Add(new GeometryModel3D(floor, floorMat) { BackMaterial = floorMat });
        group.Freeze();
        _root.Content = group;
    }

    private static void AddLine(MeshGeometry3D m, Point3D a, Point3D b, double w)
    {
        // Тонкая лента в плоскости пола.
        var dir = b - a;
        dir.Normalize();
        var side = Vector3D.CrossProduct(dir, new Vector3D(0, 1, 0)) * w;
        int i = m.Positions.Count;
        m.Positions.Add(a - side); m.Positions.Add(a + side); m.Positions.Add(b + side); m.Positions.Add(b - side);
        m.TriangleIndices.Add(i); m.TriangleIndices.Add(i + 1); m.TriangleIndices.Add(i + 2);
        m.TriangleIndices.Add(i); m.TriangleIndices.Add(i + 2); m.TriangleIndices.Add(i + 3);
    }

    private void ResetCamera()
    {
        _yaw = 35;
        _pitch = 15;
        _distance = _radius / Math.Tan(Math.PI * _camera.FieldOfView / 360) * 1.35;
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        double yaw = _yaw * Math.PI / 180, pitch = _pitch * Math.PI / 180;
        var dir = new Vector3D(Math.Cos(pitch) * Math.Cos(yaw), Math.Sin(pitch), Math.Cos(pitch) * Math.Sin(yaw));
        _camera.Position = _center + dir * _distance;
        _camera.LookDirection = -dir;
        _camera.UpDirection = new Vector3D(0, 1, 0);
        _camera.NearPlaneDistance = Math.Max(0.5, _distance / 200);
    }
}
