#nullable disable
using Godot;

namespace Arcane.Pixel;

//游戏和编辑器共用的风格资源, 调整任意参数后通知正在显示的材质
[Tool, GlobalClass]
public partial class PixelStyle : Resource
{
    /// <summary>外描边向背景扩展的格数, 角色本身不会被涂黑</summary>
    [ExportGroup("外描边和内棱")]
    [Export(PropertyHint.Range, "1,4,1")]
    public int outline_width
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = 1;

    /// <summary>同时检测斜向邻居, 让拐角更饱满</summary>
    [Export]
    public bool diagonal
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = false;

    /// <summary>内棱提亮的颜色, 亮度由根节点的 Highlight 控制</summary>
    [Export(PropertyHint.ColorNoAlpha)]
    public Color rim_color
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = Colors.White;

    /// <summary>调整内棱朝向, 取反可切换提亮的一侧</summary>
    [Export]
    public Vector3 bias
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = new(.55f,1f,.7f);

    /// <summary>最暗处的颜色</summary>
    [ExportGroup("白模分色 - 需开启白模四色分色")]
    [Export(PropertyHint.ColorNoAlpha)]
    public Color darkest
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = new Color(.20f,.29f,.51f).LinearToSrgb();

    /// <summary>背光面的颜色</summary>
    [Export(PropertyHint.ColorNoAlpha)]
    public Color shade
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = new Color(.395f,.525f,.78f).LinearToSrgb();

    /// <summary>受光面的颜色</summary>
    [Export(PropertyHint.ColorNoAlpha)]
    public Color midtone
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = new Color(.695f,.795f,.97f).LinearToSrgb();

    /// <summary>最亮处的颜色</summary>
    [Export(PropertyHint.ColorNoAlpha)]
    public Color brightest
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = new Color(1f,.97f,.87f).LinearToSrgb();

    /// <summary>低于该亮度时保留原材质, 用来保护眼睛等深色细节</summary>
    [Export(PropertyHint.Range, "0,1,0.005")]
    public float dark_cutoff
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = .12f;

    /// <summary>相机空间的分色光方向, X 向右, Y 向上, Z 朝向镜头</summary>
    [Export]
    public Vector3 light_direction
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = new(.6f,.78f,.36f);

    /// <summary>越大越依赖表面朝向, 越小越依赖原始亮度</summary>
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float light_weight
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = .62f;

    /// <summary>从最暗档进入背光档的亮度</summary>
    [Export(PropertyHint.Range, "-1,1,0.01")]
    public float shade_break
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = .03f;

    /// <summary>从背光档进入受光档的亮度</summary>
    [Export(PropertyHint.Range, "-1,1,0.01")]
    public float mid_break
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = .36f;

    /// <summary>进入最亮档的亮度, 三个分界按从小到大使用</summary>
    [Export(PropertyHint.Range, "-1,1,0.01")]
    public float bright_break
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = .68f;

    /// <summary>亮度倍率, 1 保留原亮度</summary>
    [ExportGroup("色彩调整 - 分层时只影响角色层")]
    [Export(PropertyHint.Range, "0,2,0.01")]
    public float brightness
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = 1f;

    /// <summary>明暗对比度, 1 保留原对比</summary>
    [Export(PropertyHint.Range, "0,2,0.01")]
    public float contrast
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = 1f;

    /// <summary>饱和度, 0 为灰度, 1 为原色</summary>
    [Export(PropertyHint.Range, "0,2,0.01")]
    public float saturation
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = 1f;

    /// <summary>开启后按通道减少颜色档数, 关闭时不使用抖动</summary>
    [ExportGroup("色阶和抖动")]
    [Export]
    public bool posterize
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = false;

    /// <summary>每个颜色通道保留的档数, 越小色块越明显</summary>
    [Export(PropertyHint.Range, "2,32,1")]
    public int levels
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = 8;

    /// <summary>抖动图案, 有序网格更规整, 固定噪点更粗糙</summary>
    [Export(PropertyHint.Enum, "关闭,规则点阵 4×4,固定噪点")]
    public int dither_mode
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = 1;

    /// <summary>控制相邻色阶交界处的颗粒感, 0 等于关闭抖动</summary>
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float dither_strength
    {
        get => field;
        set { field = value; EmitChanged(); }
    } = .5f;

    //将整套参数同步到目标材质 material, 不影响场景原来的灯光和模型
    internal void Apply(ShaderMaterial material)
    {
        material.SetShaderParameter(nameof(outline_width), outline_width);
        material.SetShaderParameter(nameof(diagonal), diagonal);
        material.SetShaderParameter(nameof(rim_color), rim_color);
        material.SetShaderParameter(nameof(bias), bias);
        material.SetShaderParameter(nameof(darkest), darkest);
        material.SetShaderParameter(nameof(shade), shade);
        material.SetShaderParameter(nameof(midtone), midtone);
        material.SetShaderParameter(nameof(brightest), brightest);
        material.SetShaderParameter(nameof(dark_cutoff), dark_cutoff);
        material.SetShaderParameter(nameof(light_direction), light_direction);
        material.SetShaderParameter(nameof(light_weight), light_weight);
        material.SetShaderParameter(nameof(shade_break), shade_break);
        material.SetShaderParameter(nameof(mid_break), mid_break);
        material.SetShaderParameter(nameof(bright_break), bright_break);
        material.SetShaderParameter(nameof(brightness), brightness);
        material.SetShaderParameter(nameof(contrast), contrast);
        material.SetShaderParameter(nameof(saturation), saturation);
        material.SetShaderParameter(nameof(posterize), posterize);
        material.SetShaderParameter(nameof(levels), levels);
        material.SetShaderParameter(nameof(dither_mode), dither_mode);
        material.SetShaderParameter(nameof(dither_strength), dither_strength);
    }
}

