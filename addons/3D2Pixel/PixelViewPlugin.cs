#if TOOLS
#nullable disable
using Godot;

namespace Arcane.Pixel;

//把像素视图节点, 工具菜单和预览按钮加到 Godot 编辑器里
[Tool]
public partial class PixelViewPlugin : EditorPlugin
{
    private const string Menu = "3D2Pixel · 为当前 3D 场景创建像素视图…"; //工具菜单里显示的名称
    private const CustomControlContainer Toolbar = CustomControlContainer.SpatialEditorMenu; //预览按钮所在的 3D 工具栏

    private EditorFileDialog _picker; //选择新场景保存位置的窗口
    private AcceptDialog _message; //显示操作提示的弹窗
    private string _sourcePath; //创建像素视图时要引用的原场景路径
    private PixelInspector _inspector; //为视图和风格资源显示中文属性说明
    private PixelPreview _preview; //工具栏上的实时预览控件

    //启用插件时注册节点和菜单, 再接好按钮和弹窗的信号
    public override void _EnterTree()
    {
        var panel = EditorInterface.Singleton.GetBaseControl(); //编辑器主界面, 用来取图标和挂载弹窗
        AddCustomType("3D2Pixel", "Control", GD.Load<Script>(PixelPass.Directory + "PixelView3D.cs"),
            panel.GetThemeIcon("SubViewport", "EditorIcons"));
        AddToolMenuItem(Menu, Callable.From(ChooseDestination));

        _inspector = new PixelInspector();
        AddInspectorPlugin(_inspector);

        _preview = new PixelPreview();
        AddControlToContainer(Toolbar, _preview);
        SceneSaved += _preview.Invalidate; //场景保存后让预览重新读取内容

        _picker = new EditorFileDialog
        {
            Title = "另存像素视图",
            Access = FileDialog.AccessEnum.Resources,
            FileMode = FileDialog.FileModeEnum.SaveFile
        };
        _picker.AddFilter("*.tscn", "Godot 场景");
        _picker.FileSelected += CreateView; //选好文件后再创建像素视图
        panel.AddChild(_picker);

        _message = new AcceptDialog { Title = "3D2Pixel" };
        panel.AddChild(_message);
    }

    //停用插件时移除菜单和节点类型, 断开信号并释放控件
    public override void _ExitTree()
    {
        RemoveInspectorPlugin(_inspector);
        RemoveToolMenuItem(Menu);
        RemoveCustomType("3D2Pixel");

        if (IsInstanceValid(_preview))
        {
            SceneSaved -= _preview.Invalidate;
            RemoveControlFromContainer(Toolbar, _preview);
            _preview.QueueFree();
        }

        _picker?.QueueFree();
        _message?.QueueFree();
    }

    //把 text 作为提示内容显示在屏幕中央
    private void Notice(string text)
    {
        _message.DialogText = text;
        _message.PopupCentered();
    }

    //先检查当前场景, 再让用户选择新场景的保存位置
    private void ChooseDestination()
    {
        //scene 是当前编辑的 3D 根节点, 没保存过就没有可引用的路径
        if (EditorInterface.Singleton.GetEditedSceneRoot() is not Node3D scene || scene.SceneFilePath.Length == 0)
        {
            Notice("请先打开并保存以 Node3D 为根节点的 3D 场景，再创建像素视图。");
            return;
        }

        _sourcePath = scene.SceneFilePath;
        _picker.CurrentPath = _sourcePath.GetBaseName() + "_pixel.tscn";
        _picker.PopupFileDialog();
    }

    //把原场景装进像素视图, 保存到用户选好的 path 并打开
    private void CreateView(string path)
    {
        //只允许在项目里新建场景, 避免覆盖原文件
        if (!path.StartsWith("res://") || path.GetExtension() != "tscn" || FileAccess.FileExists(path))
        {
            Notice("请在项目内选用一个新的 .tscn 文件名。已有文件会保留。");
            return;
        }

        var source = GD.Load<PackedScene>(_sourcePath); //从磁盘读出的原场景资源
        if (source == null)
        {
            Notice("无法加载原场景，请检查文件路径。");
            return;
        }

        string stylePath = path.GetBaseName() + "_style.tres"; //和新视图放在一起的风格文件
        if (FileAccess.FileExists(stylePath))
        {
            Notice("同名风格文件已存在，请换一个场景名。");
            return;
        }

        var style = new PixelStyle(); //独立保存风格, 方便在关卡里直接编辑
        if (ResourceSaver.Save(style, stylePath, ResourceSaver.SaverFlags.ChangePath) != Error.Ok)
        {
            Notice("无法保存风格文件，请检查目录。");
            return;
        }
        EditorInterface.Singleton.GetResourceFilesystem().UpdateFile(stylePath);
        var view = new PixelView3D { Name = "3D2Pixel", stage_scene = source, pixel_style = style }; //用来显示原场景的根控件
        view.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        using var packed = new PackedScene(); //暂存打包结果, 方法结束时自动释放
        var error = packed.Pack(view); //记录打包是否成功, 后面也用来检查保存结果
        view.Free(); //打包完成后就不再需要临时节点
        if (error == Error.Ok) error = ResourceSaver.Save(packed, path);
        if (error != Error.Ok)
        {
            Notice($"创建失败，{error}");
            return;
        }

        EditorInterface.Singleton.GetResourceFilesystem().UpdateFile(path);
        EditorInterface.Singleton.OpenSceneFromPath(path);
    }
}
#endif
