#nullable disable
using Godot;

namespace Arcane.Pixel;

//编辑器预览和游戏共用这里的材质创建和像素对齐方法
internal static class PixelPass
{
    internal const string Directory = "res://addons/3D2Pixel/"; //插件目录, 用来拼出脚本和着色器的路径
    //预览时从游戏材质复制到预览材质的参数名
    internal static readonly string[] Parameters =
    {
        "outline_enabled", "ink", "shadow", "highlight", "depth_threshold", "normal_threshold",
        "toon", "layer_enabled", "actor_only", "actor_z", "layer_half_width"
    };

    //判断当前是否使用支持法线纹理的 Forward+ 渲染器
    internal static bool ForwardPlus => RenderingServer.GetCurrentRenderingMethod() == "forward_plus";

    //创建覆盖画面的平面, 用 out 把材质传回去, editor 表示是否在编辑器里预览
    internal static MeshInstance3D Create(out ShaderMaterial material, bool editor = false)
    {
        material = new ShaderMaterial { Shader = GD.Load<Shader>(Directory + "pixel_edges.gdshader") };
        material.SetShaderParameter("editor_world_band", editor);
        return new MeshInstance3D
        {
            Name = "PixelEdges", Visible = false,
            Mesh = new QuadMesh { Size = new Vector2(2, 2), FlipFaces = true }, //顶点着色器会把这个平面铺满屏幕
            MaterialOverride = material, ExtraCullMargin = 16384, //加大剔除范围, 避免摄像机移动时平面消失
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
    }

    //计算整数放大倍数, height 是窗口高度, target 是目标像素高度, manual 大于 0 时直接用手动值
    internal static int Zoom(float height, int target, int manual) =>
        manual > 0 ? manual : Mathf.Clamp(Mathf.FloorToInt(height / Mathf.Max(1, target) + 0.5f), 1, 16);

    //计算小视口的尺寸, pixels 是显示尺寸, zoom 是放大倍数, padded 为真时每边多留 1 个像素
    internal static Vector2 Extent(Vector2 pixels, int zoom, bool padded) =>
        (pixels / zoom).Ceil().Max(new Vector2(2, 2)) + (padded ? new Vector2(2, 2) : Vector2.Zero);

    //把 camera 的原偏移 origin 对齐到像素格, 返回新的偏移
    //unit 是每格对应的世界长度, zoom 是放大倍数, shift 用来把画面移回原位
    internal static Vector2 Snap(Camera3D camera, Vector2 origin, float unit, int zoom, out Vector2 shift)
    {
        var basis = camera.GlobalBasis.Orthonormalized(); //摄像机的方向轴, 去掉缩放后才能用来量距离
        var eye = camera.GlobalPosition; //摄像机在世界里的位置
        var pos = new Vector2(eye.Dot(basis.X), eye.Dot(basis.Y)) + origin; //沿摄像机的右方和上方算位置, 镜头旋转后也能对齐
        var delta = pos.Snapped(Vector2.One * unit) - pos; //从当前位置移到最近像素格需要的偏移量

        shift = new Vector2(delta.X, -delta.Y) * zoom / unit; //屏幕的 Y 轴朝下, 所以这里要把 Y 取反
        return origin + delta;
    }
}
