#if TOOLS
#nullable disable
using Godot;
using System.Collections.Generic;

namespace Arcane.Pixel;

//让预览相机和编辑器看同一个 3D 世界, 预览用的节点由插件自己管理
[Tool]
public partial class PixelPreview : HBoxContainer
{
    private const uint SceneLayers = (1u << 20) - 1; //前 20 位对应普通场景的可见层
    //预览菜单里按编号排列的效果名称
    private static readonly string[] Modes = { "场景效果", "仅像素", "外描边", "外描边 + 内棱", "外描边遮罩", "内棱遮罩" };
    //从场景读取的像素网格设置名称
    private static readonly string[] Grid = { "view_mode", "target_height", "manual_scale", "stabilize" };

    private readonly Dictionary<string, Variant> _settings = new(); //缓存场景参数, 避免每帧重新加载文件
    private Button _toggle; //打开或关闭实时预览的按钮
    private MenuButton _options; //设置预览倍率和效果的菜单按钮
    private SubViewport _target, //编辑器里要跟随的视口
                        _surface; //单独绘制像素画面的视口
    private Camera3D _camera; //跟随编辑器镜头的预览相机
    private MeshInstance3D _quad; //只有预览相机能看到的全屏平面
    private ShaderMaterial _edges; //预览平面上的描边材质
    private Control _overlay; //用来裁剪预览画面的透明控件
    private TextureRect _image; //显示预览视口纹理的图片控件

    private int _mode, //预览效果编号, 0 表示跟随场景
                _scaleOverride; //手动指定的预览倍率, 0 表示跟随场景
    private bool _helpers = true; //是否显示编辑器的辅助线和操作手柄
    private bool? _toonOverride; //预览用的分色开关, null 表示沿用场景设置
    private ulong _rootId; //上次读取的场景根节点编号, 清零后会重新读取
    private uint _privateLayer; //专门给预览平面使用的可见层掩码
    private int _displayedZoom = -1; //按钮上次显示的倍率, -1 表示需要刷新

    //判断预览是否分色, 没有手动设置时就读场景里缓存的分色值 value
    private bool ToonEnabled => _toonOverride ?? (_settings.TryGetValue("toon", out var value) && value.AsBool());

    //创建 3D 工具栏上的按钮, 连接信号, 等打开预览后再逐帧更新
    public override void _Ready()
    {
        Name = "PixelView3DPreview";
        AddChild(new VSeparator());

        _toggle = new Button
        {
            Text = "3D2Pixel", Icon = GetThemeIcon("SubViewport", "EditorIcons"),
            ToggleMode = true, Flat = true, FocusMode = FocusModeEnum.None,
            TooltipText = "实时预览第一个 3D 视口，再点一次恢复原画面"
        };
        _toggle.Toggled += Toggle;
        AddChild(_toggle);

        _options = new MenuButton { Text = "自动 ▾", TooltipText = "预览设置和风格保存" };
        _options.GetPopup().IdPressed += SelectOption;
        _options.AboutToPopup += BuildMenu;
        AddChild(_options);

        var inspect = new Button { Text = "调风格", Flat = true, TooltipText = "打开游戏和预览共用的风格资源" }; //打开检查器的按钮
        inspect.Pressed += InspectStyle;
        AddChild(inspect);
        AddChild(_notice);
        SetProcess(false);
    }

    private PixelStyle _style; //当前预览和游戏共用的风格
    private readonly AcceptDialog _notice = new() { Title = "3D2Pixel" }; //没有配套风格时给出操作提示

    //保持 3D 视口可见, 用检查器直接调整游戏使用的资源
    private void InspectStyle()
    {
        _rootId = 0;
        if (!_toggle.ButtonPressed) _toggle.ButtonPressed = true;
        else _Process(0);
        if (_style == null)
        {
            _notice.DialogText = "请先在像素视图根节点为像素风格指定风格资源并保存。新建视图可用项目菜单里的 3D2Pixel 工具。";
            _notice.PopupCentered();
            return;
        }
        EditorInterface.Singleton.EditResource(_style);
    }

    //切换关卡时只监听新风格 style, 避免旧关卡的修改干扰当前画面
    private void BindStyle(PixelStyle style)
    {
        if (_style == style) return;
        if (_style != null) _style.Changed -= ApplyEffect;
        _style = style;
        if (_style != null) _style.Changed += ApplyEffect;
    }

    //每次展开菜单时重新生成选项, 勾选当前设置并禁用不支持的效果
    private void BuildMenu()
    {
        var menu = _options.GetPopup(); //菜单按钮弹出的选项列表
        menu.Clear();
        menu.AddSeparator("预览倍率");
        foreach (int n in new[] { 0, 1, 2, 3, 4, 6, 8 }) //n 是候选倍率, 0 代表跟随场景
        {
            menu.AddRadioCheckItem(n == 0 ? "跟随场景" : $"×{n}", 10 + n); //倍率选项的编号从 10 开始, 避开效果编号
            menu.SetItemChecked(menu.ItemCount - 1, n == _scaleOverride);
        }

        bool forward = PixelPass.ForwardPlus; //当前渲染器是否支持描边和分色
        menu.AddSeparator(forward ? "预览效果" : "当前渲染器仅支持基础像素");
        for (int i = 0; i < Modes.Length; i++) //i 既是效果名称的下标, 也是菜单项编号
        {
            menu.AddRadioCheckItem(Modes[i], i);
            menu.SetItemChecked(menu.ItemCount - 1, i == _mode);
            menu.SetItemDisabled(menu.ItemCount - 1, i >= 2 && !forward);
        }

        menu.AddSeparator();
        menu.AddCheckItem("显示编辑器辅助线和手柄", 20);
        menu.SetItemChecked(menu.ItemCount - 1, _helpers);
        menu.AddCheckItem("白模四档分色", 22);
        menu.SetItemChecked(menu.ItemCount - 1, ToonEnabled);
        menu.SetItemDisabled(menu.ItemCount - 1, !forward);
        menu.AddItem("恢复场景参数", 21);
        menu.AddSeparator();
        menu.AddItem("保存风格资源", 23);
        menu.SetItemDisabled(menu.ItemCount - 1, _style == null || !_style.ResourcePath.EndsWith(".tres"));
    }

    //只保存当前外部风格, 不把工具栏里临时试看的倍率和模式写入游戏
    private void SaveStyle()
    {
        if (_style == null || !_style.ResourcePath.EndsWith(".tres")) return;
        string path = _style.ResourcePath; //视图实际引用的风格文件路径
        var error = ResourceSaver.Save(_style, path); //检查写入是否成功
        if (error == Error.Ok)
        {
            EditorInterface.Singleton.GetResourceFilesystem().UpdateFile(path);
            GD.Print($"3D2Pixel 已保存风格 {path}");
            return;
        }
        _notice.DialogText = $"风格保存失败，请检查文件是否可写。{error}";
        _notice.PopupCentered();
    }

    //按菜单项编号 id 修改预览设置, 不把临时调整写回游戏场景
    private void SelectOption(long id)
    {
        switch (id)
        {
            case 23: SaveStyle(); return;
            case 20: _helpers = !_helpers; break;
            case 22: _toonOverride = !ToonEnabled; break;
            case 21:
                _mode = _scaleOverride = 0;
                _toonOverride = null;
                _rootId = 0;
                break;
            case >= 10: _scaleOverride = (int)id - 10; break;
            default: _mode = (int)id; break;
        }

        _displayedZoom = -1;
        if (!_toggle.ButtonPressed) _toggle.ButtonPressed = true;
        else ApplyEffect();
    }

    //on 为真时立即画出第一帧, 关闭时移除预览画面
    private void Toggle(bool on)
    {
        SetProcess(on);
        if (on) _Process(0);
        else
        {
            ReleaseSurface();
            _options.Text = _scaleOverride == 0 ? "自动 ▾" : $"×{_scaleOverride} ▾";
        }
    }

    //收到场景保存信号时让缓存失效, path 是保存路径, 这里对所有路径都刷新
    internal void Invalidate(string path) => _rootId = 0;

    //每帧检查编辑器正在显示的场景并同步镜头, delta 是帧间隔, 同步时不用它
    public override void _Process(double delta)
    {
        var editor = EditorInterface.Singleton; //用来访问当前场景和 3D 视口的编辑器接口
        //root 是正在编辑的 3D 场景根节点, 切到其他界面时要收起预览
        if (!IsVisibleInTree() || editor.GetEditedSceneRoot() is not Node3D root)
        {
            ReleaseSurface();
            return;
        }

        var viewport = editor.GetEditorViewport3D(0); //第一个 3D 编辑视口
        //holder 是视口的父控件, source 是编辑器当前使用的摄像机
        if (viewport?.GetParent() is not Control holder || !holder.IsVisibleInTree() ||
            viewport.GetCamera3D() is not Camera3D source)
        {
            ReleaseSurface();
            return;
        }

        //更换视口或 3D 世界后, 旧预览就不能继续用了
        if (!IsInstanceValid(_surface) || _target != viewport || _surface.World3D != viewport.FindWorld3D())
        {
            ReleaseSurface();
            Attach(viewport);
        }

        if (_rootId != root.GetInstanceId())
        {
            _rootId = root.GetInstanceId();
            ReadSettings(root);
            ApplyEffect();
        }
        Follow(source);
    }

    //从像素视图节点 view 复制网格参数和着色器参数
    private void CopySettings(PixelView3D view)
    {
        BindStyle(view.pixel_style);
        foreach (var key in Grid) _settings[key] = view.Get(key); //key 是网格属性名
        foreach (var key in PixelPass.Parameters) _settings[key] = view.Get(key); //key 是材质参数名
    }

    //给正在编辑的关卡根节点 root 找到配套的像素视图设置
    private void ReadSettings(Node3D root)
    {
        var defaults = new PixelView3D(); //临时节点, 只用来读取插件默认值
        CopySettings(defaults);
        defaults.Free();

        string path = root.SceneFilePath; //当前关卡的文件路径, 用来匹配像素视图
        if (path.Length == 0) return;
        //opened 是已打开的场景根节点, 优先读取还没保存的修改
        foreach (var opened in EditorInterface.Singleton.GetOpenSceneRoots())
        {
            //view 是正在引用当前关卡的像素视图
            if (opened is PixelView3D view && view.stage_scene?.ResourcePath == path)
            {
                CopySettings(view);
                return;
            }
        }

        //file 依次取项目主场景和关卡旁的像素场景路径, 只读取保存的数据, 不运行关卡
        foreach (string file in new[] { ProjectSettings.GetSetting("application/run/main_scene", "").AsString(),
                                         path.GetBaseName() + "_pixel.tscn" })
        {
            if (string.IsNullOrEmpty(file) || !ResourceLoader.Exists(file, "PackedScene")) continue;
            var state = GD.Load<PackedScene>(file)?.GetState(); //场景文件里保存的节点和属性信息
            if (state == null || state.GetNodeCount() == 0) continue;

            var props = new Dictionary<string, Variant>(); //收集根节点的属性名和属性值
            for (int i = 0; i < state.GetNodePropertyCount(0); i++) //i 是根节点的第几个属性
                props[state.GetNodePropertyName(0, i)] = state.GetNodePropertyValue(0, i);

            //stage 是像素视图引用的关卡资源, 路径不符就继续找
            if (!props.TryGetValue("stage_scene", out var stage) || stage.As<PackedScene>()?.ResourcePath != path)
                continue;
            if (props.TryGetValue("pixel_style", out var resource)) //resource 是保存在视图里的风格引用
                BindStyle(resource.As<PixelStyle>());
            foreach (var pair in props) //pair 是一组属性名和值, 只复制插件认识的设置
                if (_settings.ContainsKey(pair.Key)) _settings[pair.Key] = pair.Value;
            return;
        }
    }

    //找一个编辑器相机都看不到的层给预览平面, 找不到就返回 0
    private static uint FindPrivateLayer()
    {
        uint used = SceneLayers; //已占用的层, 先把普通场景用的前 20 层排除
        for (int i = 0; i < 4; i++) //i 是编辑器的视口编号, 把各个相机可见的层也排除
            used |= EditorInterface.Singleton.GetEditorViewport3D(i)?.GetCamera3D()?.CullMask ?? 0;

        for (int bit = 20; bit < 31; bit++) //bit 是候选层在掩码里的位数, 从第 21 层开始找
            if ((used & (1u << bit)) == 0) return 1u << bit;
        return 0;
    }

    //为编辑器视口 viewport 创建预览视口, 相机和显示画面的控件
    private void Attach(SubViewport viewport)
    {
        _target = viewport;
        _surface = new SubViewport
        {
            Name = "PixelPreviewSurface", World3D = viewport.FindWorld3D(),
            GuiDisableInput = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        AddChild(_surface);

        _camera = new Camera3D();
        _surface.AddChild(_camera);
        _camera.Current = true;

        //只有找到空闲层时才创建描边平面, 避免其他视口也看到它
        _privateLayer = FindPrivateLayer();
        if (PixelPass.ForwardPlus && _privateLayer != 0)
        {
            _quad = PixelPass.Create(out _edges, true);
            _quad.Layers = _privateLayer;
            _camera.AddChild(_quad);
        }

        //让鼠标事件穿过预览控件, 这样还能选中物体和转动镜头
        _overlay = new Control { Name = "PixelView3DOverlay", MouseFilter = MouseFilterEnum.Ignore, ClipContents = true };
        viewport.GetParent().AddChild(_overlay);
        _overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _image = new TextureRect
        {
            MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            TextureFilter = TextureFilterEnum.Nearest, Texture = _surface.GetTexture()
        };
        _overlay.AddChild(_image);
    }

    //把当前选择的效果和场景里的参数应用到预览材质
    private void ApplyEffect()
    {
        if (_edges == null || _settings.Count == 0) return;
        int effective = _mode == 0 ? _settings["view_mode"].AsInt32() : _mode; //菜单选了跟随场景时, 用场景自己的显示模式
        _quad.Visible = effective >= 2;
        //key 是要从缓存传给材质的参数名
        foreach (var key in PixelPass.Parameters) _edges.SetShaderParameter(key, _settings[key]);
        if (_style != null) _style.Apply(_edges);
        else
        {
            using var defaults = new PixelStyle(); //没有指定风格的关卡使用默认参数
            defaults.Apply(_edges);
        }
        _edges.SetShaderParameter("toon", ToonEnabled);
        _edges.SetShaderParameter("mode", Mathf.Max(0, effective - 1));
    }

    //让预览相机跟随编辑器相机 source, 再把小视口画面放大到原来的取景范围
    private void Follow(Camera3D source)
    {
        Vector2 pixels = _target.Size; //原视口的宽高, 单位是屏幕像素
        if (pixels.X < 2 || pixels.Y < 2) return;

        //优先用预览指定的倍率, 没指定就读场景设置
        int manual = _scaleOverride > 0 ? _scaleOverride : _settings["manual_scale"].AsInt32();
        int zoom = PixelPass.Zoom(pixels.Y, _settings["target_height"].AsInt32(), manual); //预览画面实际使用的整数放大倍数
        if (_mode == 0 && _settings["view_mode"].AsInt32() == 0) zoom = 1;
        if (_displayedZoom != zoom)
        {
            _options.Text = _scaleOverride > 0 ? $"×{zoom} ▾" : $"自动 ×{zoom} ▾";
            _displayedZoom = zoom;
        }

        bool ortho = source.Projection == Camera3D.ProjectionType.Orthogonal; //当前编辑器相机是否使用正交投影
        bool snap = ortho && _settings["stabilize"].AsBool() && zoom > 1; //是否需要把预览相机对齐像素格
        var extent = PixelPass.Extent(pixels, zoom, snap); //小视口需要的像素尺寸, 包含对齐用的余量
        if (_surface.Size != (Vector2I)extent) _surface.Size = (Vector2I)extent;

        //只改预览相机, 保留编辑器相机原来的设置
        _camera.GlobalTransform = source.GlobalTransform;
        _camera.KeepAspect = source.KeepAspect;
        _camera.Environment = source.Environment;
        _camera.Attributes = source.Attributes;
        _camera.CullMask = (_helpers ? source.CullMask : source.CullMask & SceneLayers) | _privateLayer;

        var offset = new Vector2(source.HOffset, source.VOffset); //从编辑器相机复制来的水平和垂直偏移
        var shift = Vector2.Zero; //像素对齐后需要补回的画面位移
        if (ortho)
        {
            bool keepY = source.KeepAspect == Camera3D.KeepAspectEnum.Height; //相机是否保持竖直方向的取景范围
            float unit = source.Size / (keepY ? pixels.Y : pixels.X); //原视口一个像素对应的世界长度
            _camera.SetOrthogonal(unit * zoom * (keepY ? extent.Y : extent.X), source.Near, source.Far);
            if (snap) offset = PixelPass.Snap(source, offset, unit * zoom, zoom, out shift);
        }
        else if (source.Projection == Camera3D.ProjectionType.Frustum)
            _camera.SetFrustum(source.Size, source.FrustumOffset, source.Near, source.Far);
        else _camera.SetPerspective(source.Fov, source.Near, source.Far);

        _camera.HOffset = offset.X;
        _camera.VOffset = offset.Y;

        var ratio = _overlay.Size / pixels; //把视口像素换成覆盖控件坐标的比例
        _image.Size = extent * zoom * ratio;
        _image.Position = ((pixels - extent * zoom) * .5f + shift).Round() * ratio;
    }

    //关闭预览时先隐藏画面并停止渲染, 再释放节点和清空引用
    private void ReleaseSurface()
    {
        if (IsInstanceValid(_overlay))
        {
            _overlay.Hide();
            _overlay.QueueFree();
        }

        if (IsInstanceValid(_surface))
        {
            if (IsInstanceValid(_quad)) _quad.Hide();
            _surface.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            _surface.QueueFree();
        }

        BindStyle(null);
        _overlay = null;
        _image = null;
        _surface = _target = null;
        _camera = null;
        _quad = null;
        _edges = null;
        _rootId = 0;
        _displayedZoom = -1;
    }

    //工具栏控件离开节点树时清理预览资源
    public override void _ExitTree() => ReleaseSurface();
}
#endif
