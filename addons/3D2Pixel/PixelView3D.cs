#nullable disable
using Godot;

namespace Arcane.Pixel;

//用小视口渲染 3D 关卡, 界面仍按原分辨率显示
[Tool]
public partial class PixelView3D : Control
{
    /// <summary>展开调整线宽, 配色和抖动, 可以让多个关卡共用同一个 .tres 文件</summary>
    [Export]
    public PixelStyle pixel_style
    {
        get => field;
        set
        {
            if (field == value) return;
            if (edges != null && field != null) field.Changed -= RefreshStyle;
            field = value;
            if (edges != null && field != null) field.Changed += RefreshStyle;
            RefreshStyle();
        }
    }

    //运行时换风格或调整参数后更新材质, 清空资源时恢复默认值
    private void RefreshStyle()
    {
        if (!IsInstanceValid(edges)) return;
        if (pixel_style != null) pixel_style.Apply(edges);
        else
        {
            using var defaults = new PixelStyle(); //临时读取初始参数, 避免残留上一套颜色
            defaults.Apply(edges);
        }
    }

    //视图被释放前断开资源信号, 避免共享风格继续调用旧视图
    public override void _ExitTree()
    {
        if (edges != null && pixel_style != null) pixel_style.Changed -= RefreshStyle;
    }

    private PackedScene _stage; //保存要加载的关卡资源
    private int _height = 360, //保存目标像素高度
                _scale, //保存手动放大倍数
                _mode = 3; //保存当前显示模式的编号
    private bool _stabilize = true; //记录是否开启相机对齐

    /// <summary>拖入带活动 Camera3D 的关卡场景, 这里的属性名要和场景文件里的一致</summary>
    [Export]
    public PackedScene stage_scene
    {
        get => _stage;
        set { _stage = value; if (Engine.IsEditorHint()) UpdateConfigurationWarnings(); }
    }

    /// <summary>自动计算放大倍数时希望画面在竖直方向有多少个像素</summary>
    [ExportGroup("像素网格")]
    [Export(PropertyHint.Range, "16,2160,1,or_greater")]
    public int target_height
    {
        get => _height;
        set { _height = Mathf.Max(1, value); _layout(); }
    }

    /// <summary>手动设置放大倍数, 0 表示自动, 3 表示每格占 3x3 个屏幕像素</summary>
    [Export(PropertyHint.Range, "0,16,1")]
    public int manual_scale
    {
        get => _scale;
        set { _scale = Mathf.Clamp(value, 0, 16); _layout(); }
    }

    /// <summary>选择原画面, 基础像素, 描边效果或调试遮罩</summary>
    [Export(PropertyHint.Enum, "原始三维,仅像素,外描边,组合模式,外描边遮罩,内棱遮罩")]
    public int view_mode
    {
        get => _mode;
        set { _mode = Mathf.Clamp(value, 0, 5); _layout(); }
    }

    /// <summary>让正交相机对齐像素格来减少抖动, 透视相机会跳过这一步</summary>
    [Export]
    public bool stabilize
    {
        get => _stabilize;
        set { _stabilize = value; _layout(); }
    }

    /// <summary>允许运行时用快捷键切换效果并显示当前设置</summary>
    [Export]
    public bool debug_shortcuts { get; set; }

    private bool _outline = true, //外描边开关
                 _toon, //白模分色开关
                 _layer, //横版分层开关
                 _actorOnly = true; //是否只处理角色所在的深度范围
    private float _shadow = .945f, //外描边混色强度
                  _highlight = .20f, //内棱提亮强度
                  _depth = .155f, //识别轮廓需要的深度差
                  _normal = .68f, //识别内棱需要的法线差
                  _actorZ, //角色层中心的世界 Z 坐标
                  _halfWidth = .98f; //从角色层中心到任一侧边界的距离
    private Color _ink = new(.095f, .124f, .24f); //保存描边颜色

    /// <summary>是否在物体轮廓外侧画线</summary>
    [ExportGroup("描边和分色")]
    [Export]
    public bool outline_enabled
    {
        get => _outline;
        set { _outline = value; SetUniform(nameof(outline_enabled), value); }
    }

    /// <summary>设置外描边使用的颜色</summary>
    [Export(PropertyHint.ColorNoAlpha)]
    public Color ink
    {
        get => _ink;
        set { _ink = value; SetUniform(nameof(ink), value); }
    }

    /// <summary>控制外描边颜色和原画面的混合比例</summary>
    [Export(PropertyHint.Range, "0,1,0.005")]
    public float shadow
    {
        get => _shadow;
        set { _shadow = value; SetUniform(nameof(shadow), value); }
    }

    /// <summary>控制模型内部转折处的高光强度</summary>
    [Export(PropertyHint.Range, "0,1,0.005")]
    public float highlight
    {
        get => _highlight;
        set { _highlight = value; SetUniform(nameof(highlight), value); }
    }

    /// <summary>相邻像素的深度差超过这个值才算轮廓, 调低后更容易画出边线</summary>
    [Export(PropertyHint.Range, "0.01,1,0.005,or_greater")]
    public float depth_threshold
    {
        get => _depth;
        set { _depth = value; SetUniform(nameof(depth_threshold), value); }
    }

    /// <summary>控制识别表面转折的灵敏度, 调低后会显示更多内棱</summary>
    [Export(PropertyHint.Range, "0.01,2,0.01")]
    public float normal_threshold
    {
        get => _normal;
        set { _normal = value; SetUniform(nameof(normal_threshold), value); }
    }

    /// <summary>把浅色白模分成四档明暗, 关闭时保留原材质颜色</summary>
    [Export]
    public bool toon
    {
        get => _toon;
        set { _toon = value; SetUniform(nameof(toon), value); }
    }

    /// <summary>横版相机朝世界负 Z 轴拍摄时可按深度分层, 关闭时处理全场</summary>
    [ExportGroup("横版分层")]
    [Export]
    public bool layer_enabled
    {
        get => _layer;
        set { _layer = value; SetUniform(nameof(layer_enabled), value); }
    }

    /// <summary>开启分层后用这个开关选择只处理角色层还是处理全场</summary>
    [Export]
    public bool actor_only
    {
        get => _actorOnly;
        set { _actorOnly = value; SetUniform(nameof(actor_only), value); }
    }

    /// <summary>设置角色所在平面的世界 Z 坐标</summary>
    [Export]
    public float actor_z
    {
        get => _actorZ;
        set { _actorZ = value; SetUniform(nameof(actor_z), value); }
    }

    /// <summary>设置角色平面前后各多远的物体算在同一层</summary>
    [Export(PropertyHint.Range, "0.01,100,0.01,or_greater")]
    public float layer_half_width
    {
        get => _halfWidth;
        set { _halfWidth = value; SetUniform(nameof(layer_half_width), value); }
    }

    public SubViewportContainer screen; //把小视口画面按整数倍放大的容器
    public SubViewport world; //单独渲染关卡的低分辨率视口
    public Node3D stage; //实例化后的关卡根节点
    public Camera3D camera; //关卡里正在使用的摄像机
    public MeshInstance3D quad; //承载全屏着色器的平面
    public ShaderMaterial edges; //控制描边和分色的材质
    public Label hint; //显示调试信息的文字
    public int zoom = 1; //当前实际使用的放大倍数
    private Timer _timer; //到时间就隐藏调试信息的计时器
    private Vector2 _origin, //画面居中时容器的左上角位置
                    _baseOffset; //对齐前相机原有的水平和垂直偏移
    private float _framing, //相机原本要拍到的范围
                  _appliedSize; //插件上次写入的相机尺寸, 用来识别外部变焦
    private bool _wasOrtho, //上次布局时是否使用正交相机
                 _keepHeight; //调整宽高比时是否保持高度

    //检查有没有指定关卡, 没有就给编辑器返回一条提示
    public override string[] _GetConfigurationWarnings() =>
        stage_scene == null ? new[] { "请把已保存的 3D 场景拖到关卡场景。" } : System.Array.Empty<string>();

    //游戏开始时创建视口, 加载关卡并连接摄像机
    public override void _Ready()
    {
        //编辑器有单独的预览控件, 这里再运行一次就会重复加载关卡
        if (Engine.IsEditorHint())
        {
            SetProcess(false);
            SetProcessUnhandledKeyInput(false);
            return;
        }

        //不能把当前场景当作自己的关卡, 否则会一直创建自己
        if (stage_scene == null || (SceneFilePath.Length > 0 && stage_scene.ResourcePath == SceneFilePath))
        {
            GD.PushWarning("3D2Pixel 需要独立的 Stage Scene。");
            SetProcess(false);
            return;
        }

        var instance = stage_scene.Instantiate(); //从关卡资源创建出来的节点
        if (instance is not Node3D level) //检查根节点类型, 通过后用 level 访问这个 3D 节点
        {
            instance?.Free();
            GD.PushError("3D2Pixel 的 Stage Scene 必须以 Node3D 为根。");
            SetProcess(false);
            return;
        }
        stage = level;
        if (Size.X <= 0 || Size.Y <= 0) SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Ignore;

        //最近邻过滤可以让放大后的像素边缘保持清晰
        screen = new SubViewportContainer
        {
            Name = "Screen", TextureFilter = TextureFilterEnum.Nearest,
            Stretch = true, Size = Size.Max(Vector2.One)
        };
        AddChild(screen);
        MoveChild(screen, 0);

        //给关卡独立的 3D 世界, 避免和外层场景混在一起
        world = new SubViewport
        {
            Name = "World", OwnWorld3D = true, HandleInputLocally = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        screen.AddChild(world);
        world.AddChild(stage);

        //描边需要读取法线纹理, 其他渲染方式仍然可以显示基础像素效果
        if (PixelPass.ForwardPlus)
        {
            quad = PixelPass.Create(out edges);
            quad.TopLevel = true;
            //key 是当前参数名, 按同名属性给材质设置初始值
            foreach (var key in PixelPass.Parameters) SetUniform(key, Get(key));
            if (pixel_style != null) pixel_style.Changed += RefreshStyle;
            RefreshStyle();
            world.AddChild(quad);
        }
        else if (view_mode >= 2) GD.PushWarning("3D2Pixel 的描边和分色需要 Forward+，当前使用基础像素模式。");

        if (debug_shortcuts) BuildHint();
        GetViewport().SizeChanged += _layout;
        Resized += _layout;
        BindCamera(world.GetCamera3D());
        if (camera == null) GD.PushWarning("3D2Pixel 正在等待活动的 Camera3D。");
    }

    //按参数名 name 把新值 value 传给着色器, 材质还没创建时跳过
    private void SetUniform(string name, Variant value) => edges?.SetShaderParameter(name, value);

    //切换到新摄像机 next, 先把旧相机的尺寸和偏移还原
    private void BindCamera(Camera3D next)
    {
        if (IsInstanceValid(camera))
        {
            camera.Size = _framing;
            camera.HOffset = _baseOffset.X;
            camera.VOffset = _baseOffset.Y;
        }

        camera = next;
        if (camera != null)
        {
            _framing = camera.Size;
            _baseOffset = new Vector2(camera.HOffset, camera.VOffset);
        }
        _layout();
    }

    //根据窗口大小和显示模式重新计算像素格, 同时保持相机取景范围
    public void _layout()
    {
        if (!IsInstanceValid(world) || !IsInsideTree() || Size.X <= 0 || Size.Y <= 0) return;

        var canvas = GetViewport().GetStretchTransform() * GetGlobalTransformWithCanvas(); //从控件坐标换算到实际屏幕坐标的变换
        var pixels = (Size * canvas.Scale.Abs()).Round().Max(Vector2.One); //控件在屏幕上实际占用的像素数
        zoom = view_mode == 0 ? 1 : PixelPass.Zoom(pixels.Y, target_height, manual_scale);

        if (quad != null)
        {
            quad.Visible = view_mode >= 2 && IsInstanceValid(camera);
            SetUniform("mode", Mathf.Max(0, view_mode - 1));
        }

        world.Msaa3D = view_mode == 0 ? Viewport.Msaa.Msaa4X : Viewport.Msaa.Disabled;
        _wasOrtho = IsInstanceValid(camera) && camera.Projection == Camera3D.ProjectionType.Orthogonal;
        _keepHeight = !_wasOrtho || camera.KeepAspect == Camera3D.KeepAspectEnum.Height;
        //小视口的尺寸, 对齐相机时给四周留出余量
        var extent = PixelPass.Extent(pixels, zoom, _wasOrtho && view_mode != 0 && stabilize);
        if (_wasOrtho)
        {
            _appliedSize = _framing * zoom * (_keepHeight ? extent.Y / pixels.Y : extent.X / pixels.X);
            camera.Size = _appliedSize;
        }

        screen.StretchShrink = zoom;
        screen.Size = extent * zoom;
        screen.Scale = Size / pixels;
        _origin = (pixels - screen.Size) * .5f;
        AlignCamera();
        OnGridChanged();
    }

    //留给子类的方法, 像素格变化后可以在这里更新自己的显示内容
    protected virtual void OnGridChanged() { }

    //每帧检查相机是否切换或变焦, delta 是距上一帧的秒数, 这里只需要当前位置
    public override void _Process(double delta)
    {
        if (!IsInstanceValid(world)) return;
        var current = world.GetCamera3D(); //视口这一帧正在使用的相机
        if (current != camera || (!IsInstanceValid(camera) && _wasOrtho))
        {
            BindCamera(current);
            return;
        }

        if (!IsInstanceValid(camera)) return;
        bool ortho = camera.Projection == Camera3D.ProjectionType.Orthogonal; //这一帧是否使用正交投影
        //相机尺寸和插件上次写入的值不一样时, 把它当作新的取景范围
        if (ortho && !Mathf.IsEqualApprox(camera.Size, _appliedSize))
        {
            _framing = camera.Size;
            _layout();
        }
        else if (ortho != _wasOrtho || (ortho && _keepHeight != (camera.KeepAspect == Camera3D.KeepAspectEnum.Height)))
            _layout();
        else AlignCamera();
    }

    //让相机按整格移动, 再移动显示容器补回差值
    private void AlignCamera()
    {
        if (!IsInstanceValid(camera)) return;
        if (quad != null) quad.GlobalPosition = camera.GlobalPosition;

        var shift = Vector2.Zero; //画面需要补偿的屏幕像素数, 默认不用补偿
        var offset = _baseOffset; //这次要写回相机的偏移, 默认沿用原值
        if (stabilize && view_mode != 0 && _wasOrtho)
        {
            float unit = camera.Size / (_keepHeight ? world.Size.Y : world.Size.X); //一个小视口像素对应的世界长度
            offset = PixelPass.Snap(camera, _baseOffset, unit, zoom, out shift);
        }

        screen.Position = (_origin + shift).Round() * screen.Scale;
        camera.HOffset = offset.X;
        camera.VOffset = offset.Y;
    }

    //从还没被处理的输入事件 input 里读取调试快捷键
    public override void _UnhandledKeyInput(InputEvent input)
    {
        //key 只保留刚按下的按键, 避免长按时反复切换开关
        if (!debug_shortcuts || world == null || input is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.Keycode)
        {
            case >= Key.Key0 and <= Key.Key5: view_mode = (int)key.Keycode - (int)Key.Key0; break;
            case Key.Minus or Key.Equal or Key.Plus:
                manual_scale = Mathf.Max(1, zoom + (key.Keycode == Key.Minus ? -1 : 1));
                if (view_mode == 0) view_mode = 3;
                break;
            case Key.Backspace: manual_scale = 0; break;
            case Key.P: stabilize = !stabilize; break;
            case Key.T: toon = !toon; break;
            case Key.B: outline_enabled = !outline_enabled; break;
            case Key.O when layer_enabled: actor_only = !actor_only; break;
            default: return;
        }

        show_status();
        GetViewport().SetInputAsHandled();
    }

    //短暂显示当前效果, 放大倍数和已经启用的选项
    public void show_status()
    {
        if (hint == null) BuildHint();
        //names 按模式编号存放提示文字, 关闭描边时名称也跟着变
        string[] names = { "原始 3D", "仅像素", outline_enabled ? "外描边" : "无描边",
            outline_enabled ? "外描边 + 内棱" : "仅内棱", "外描边遮罩", "内棱遮罩" };
        int mode = PixelPass.ForwardPlus ? view_mode : Mathf.Min(1, view_mode); //当前渲染器实际能显示的模式
        hint.Text = $"{names[mode]}   ·   ×{zoom}";
        if (mode >= 2)
        {
            hint.Text += layer_enabled && actor_only ? "   ·   角色" : "   ·   全场";
            if (mode < 4 && toon) hint.Text += "   ·   分色";
        }
        if (mode != 0 && stabilize && _wasOrtho) hint.Text += "   ·   相机对齐";

        hint.Show();
        _timer.Start();
    }

    //创建提示文字和一次性计时器, 让提示在 1.75 秒后自动隐藏
    private void BuildHint()
    {
        hint = new Label { Name = "Hint", Visible = false, Position = new Vector2(16, 12), MouseFilter = MouseFilterEnum.Ignore };
        hint.AddThemeColorOverride("font_outline_color", new Color(.036f, .064f, .12f));
        hint.AddThemeConstantOverride("outline_size", 6);
        hint.AddThemeFontSizeOverride("font_size", 17);
        AddChild(hint);

        _timer = new Timer { OneShot = true, WaitTime = 1.75 };
        _timer.Timeout += hint.Hide;
        AddChild(_timer);
    }
}
