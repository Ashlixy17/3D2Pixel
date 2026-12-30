#if TOOLS
#nullable disable
using Godot;
using System.Collections.Generic;

namespace Arcane.Pixel;

//只翻译本插件的检查器, 场景存档和 C# 继续使用原来的属性名
[Tool]
public partial class PixelInspector : EditorInspectorPlugin
{
    //按导出属性名查找中文标签和鼠标悬停说明
    private static readonly Dictionary<string, (string Label, string Help)> Captions = new()
    {
        [nameof(PixelView3D.pixel_style)] = ("像素风格",
            "选择保存描边、配色和抖动的风格文件。多个关卡共用同一份文件时，修改会一起生效。"),
        [nameof(PixelView3D.stage_scene)] = ("关卡场景",
            "拖入带有活动相机的三维关卡。运行时会把这个关卡画成像素画面。请勿选择当前视图自身。"),
        [nameof(PixelView3D.target_height)] = ("目标像素高度",
            "自动倍率下希望画面纵向保留的像素数。调大后细节更多，调小后像素块更粗。倍率按整数变化，相近的值可能看起来一样。"),
        [nameof(PixelView3D.manual_scale)] = ("像素放大倍数",
            "设为 0 时按目标像素高度自动计算。调大后像素块更大，细节更少。调小后画面更细腻，1 表示不放大。"),
        [nameof(PixelView3D.view_mode)] = ("显示模式",
            "原始三维保留原分辨率。仅像素只降低分辨率。外描边和组合模式可调色，组合模式还会提亮内棱。两种遮罩用白色标出检测到的边线。"),
        [nameof(PixelView3D.stabilize)] = ("相机像素对齐",
            "开启后让正交相机按像素格取景，减轻移动时轮廓闪烁。关闭后相机可连续移动。透视相机不受影响。"),
        [nameof(PixelView3D.debug_shortcuts)] = ("调试快捷键",
            "开启后可在游戏中用 0 到 5 切换模式，用加减键调整倍率，按退格键恢复自动。关闭后插件不占用这些按键。"),
        [nameof(PixelView3D.outline_enabled)] = ("启用外描边",
            "开启后在轮廓外侧画线，保留手脚原有宽度。关闭后隐藏外线，仍可单独查看内棱和遮罩。"),
        [nameof(PixelView3D.ink)] = ("外描边颜色",
            "选择轮廓线的颜色。深色让浅色角色更突出，浅色适合深色背景。实际深浅还受外描边强度影响。"),
        [nameof(PixelView3D.shadow)] = ("外描边强度",
            "控制外线颜色盖住背景的程度。调大后线条更实，调小后更透。0 完全透明，1 完全使用描边颜色。"),
        [nameof(PixelView3D.highlight)] = ("内棱亮度",
            "控制组合模式下模型转折处的亮线。调大后亮线更醒目，调小后更柔和。0 关闭提亮。"),
        [nameof(PixelView3D.depth_threshold)] = ("轮廓深度阈值",
            "相邻像素前后相差多远才画外线。调大后只保留明显的前后边界，调小后细小高低差也会出线，过小容易出现杂线。"),
        [nameof(PixelView3D.normal_threshold)] = ("内棱识别阈值",
            "表面方向变化多大才算内棱。调大后只突出明显转折，调小后平缓曲面也会出现亮线。亮线太多时调大。"),
        [nameof(PixelView3D.toon)] = ("白模四色分色",
            "开启后按明暗把模型分为四种颜色，可在像素风格里换色。关闭后保留材质原色，适合带贴图的模型。"),
        [nameof(PixelView3D.layer_enabled)] = ("启用横版分层",
            "开启后按世界纵深划分角色层，适合朝负 Z 轴拍摄的横版镜头。关闭后效果作用于全场。"),
        [nameof(PixelView3D.actor_only)] = ("仅角色层描边",
            "开启后只为角色层描边。关闭后场景其他物体也参与描边。需先开启横版分层，分色范围不随此开关变化。"),
        [nameof(PixelView3D.actor_z)] = ("角色层中心位置",
            "设置角色层中心的世界 Z 坐标。调大向正 Z 方向移动，调小向负 Z 方向移动。通常设为角色所在的 Z 坐标。"),
        [nameof(PixelView3D.layer_half_width)] = ("角色层半厚度",
            "从中心向前后各包含多远。调大后手脚不易漏掉，也可能包含背景。调小后范围更窄，过小会漏掉伸出的肢体。"),
        [nameof(PixelStyle.outline_width)] = ("外描边宽度",
            "以低分辨率像素为单位向外画线。调大后轮廓更粗，调小后更精细。建议从 1 格开始，粗线会增加渲染开销。"),
        [nameof(PixelStyle.diagonal)] = ("检测斜角",
            "开启后额外检查四个斜角，转角更饱满，斜线更容易连起来。关闭后只检查上下左右，线条更轻，渲染开销更低。"),
        [nameof(PixelStyle.rim_color)] = ("内棱颜色",
            "选择表面转折处叠加的亮光颜色。偏白会均匀提亮，偏蓝或偏黄可以做出冷暖光。需使用组合模式并调高内棱亮度。"),
        [nameof(PixelStyle.bias)] = ("内棱方向权重",
            "决定转折的哪一侧出现亮线。某个分量的绝对值越大，该方向影响越强。接近 0 时影响减弱，改成相反符号可换边。"),
        [nameof(PixelStyle.darkest)] = ("最暗处颜色",
            "控制四档里最暗的阴影。调亮可看清暗部细节，调暗可加深阴影。低于深色保护阈值的原色会保留。"),
        [nameof(PixelStyle.shade)] = ("背光面颜色",
            "控制第二档阴影的颜色。调亮后背光面更柔和，调暗后背光面更接近最暗处。"),
        [nameof(PixelStyle.midtone)] = ("受光面颜色",
            "控制第三档受光面的主色。调亮后模型整体更明快，调暗后与最亮处的反差更强。"),
        [nameof(PixelStyle.brightest)] = ("最亮处颜色",
            "控制光照最强区域的颜色。调亮会突出高光，调暗会减弱反光感。想改变高光面积，请调高光分界。"),
        [nameof(PixelStyle.dark_cutoff)] = ("深色保护阈值",
            "低于这个亮度的像素不参加白模分色。调大后保留更多原色，调小后更多暗部会换色。眼睛被染色时可调大。"),
        [nameof(PixelStyle.light_direction)] = ("分色光方向",
            "在相机视角下，增大 X、Y、Z 分别让光偏向右方、上方、镜头。减小则偏向反方向。只看方向，等比例放大不会变亮。"),
        [nameof(PixelStyle.light_weight)] = ("光照方向权重",
            "控制分色依据。调大后更看重表面朝向，模型起伏更明显。调小后更依赖材质和场景原有亮度。"),
        [nameof(PixelStyle.shade_break)] = ("背光分界",
            "从最暗处进入背光面的亮度门槛。调大后最暗区域扩大，调小后背光色更早出现。建议低于受光分界。"),
        [nameof(PixelStyle.mid_break)] = ("受光分界",
            "从背光面进入受光面的亮度门槛。调大后阴影扩大，调小后受光面扩大。建议放在背光分界和高光分界之间。"),
        [nameof(PixelStyle.bright_break)] = ("高光分界",
            "进入最亮一档的亮度门槛。调大后高光更集中，调小后高光面积扩大。建议高于受光分界。"),
        [nameof(PixelStyle.brightness)] = ("亮度",
            "控制画面明暗。1 保持原亮度，调大后更亮，调小后更暗。过亮时浅色细节可能看不清。"),
        [nameof(PixelStyle.contrast)] = ("对比度",
            "控制亮部和暗部之间的差距。1 保持原对比，调大后明暗更分明，调小后颜色更接近中灰。"),
        [nameof(PixelStyle.saturation)] = ("饱和度",
            "控制颜色的鲜艳程度。1 保持原色，调大后更鲜艳，调小后更灰。0 变为黑白灰。"),
        [nameof(PixelStyle.posterize)] = ("启用减色",
            "开启后将连续的颜色压缩成有限的色阶，形成清晰色块。关闭后保留连续渐变，同时停用抖动。"),
        [nameof(PixelStyle.levels)] = ("每通道色阶数",
            "开启减色后，红绿蓝各自保留多少档。调大后过渡更平滑，调小后色块更明显。这里不是整张图的颜色总数。"),
        [nameof(PixelStyle.dither_mode)] = ("抖动图案",
            "开启减色后，在相邻色阶间插入点阵。规则点阵排列整齐，固定噪点更粗糙。关闭后色块直接交界。"),
        [nameof(PixelStyle.dither_strength)] = ("抖动强度",
            "开启减色并选择抖动图案后生效。调大后颗粒更明显，色阶边界更柔和。调小后画面更干净，0 表示不抖动。"),
    };

    private bool _creating; //创建原生编辑器时避免再次进入自己的属性解析方法

    //只接管像素视图及其子类和风格资源, obj 是检查器当前显示的对象
    public override bool _CanHandle(GodotObject obj) => !_creating && obj is PixelView3D or PixelStyle;

    //用 obj 和 name 找到属性, 保留 type 类型, hint 提示, hintText 范围和 usage 用途
    //wide 表示检查器是否允许宽布局, 没有翻译的属性交还给 Godot
    public override bool _ParseProperty(GodotObject obj, Variant.Type type, string name,
        PropertyHint hint, string hintText, PropertyUsageFlags usage, bool wide)
    {
        if (_creating || !Captions.TryGetValue(name, out var text)) return false; //text 是这一行的中文名称和说明

        EditorProperty row; //继续使用原生滑杆, 颜色选择器和资源选择器
        _creating = true;
        try
        {
            row = EditorInspector.InstantiatePropertyEditor(obj, type, name, hint, hintText, (uint)usage, wide);
        }
        finally
        {
            _creating = false;
        }
        if (row == null) return false;

        row.Ready += () => AddHelp(row, text.Help);
        AddPropertyEditor(name, row, false, text.Label);
        return true;
    }

    //把说明 help 交给属性行 row 的标签容器和输入控件, 不遮挡点击和拖动
    private static void AddHelp(EditorProperty row, string help)
    {
        string tooltip = help.Replace("。", "。\n").TrimEnd(); //每句单独一行, 方便对照调大和调小的效果
        foreach (var child in row.GetChildren(true)) //child 包括 Godot 在标签左右创建的内部容器
        {
            if (child is not Control control || control is EditorInspector) continue; //control 是这一行的直接子控件
            control.TooltipText = tooltip;
        }
    }
}
#endif
