using System;
using Godot;

namespace Aurora.Features;

internal sealed class Sheet
{
    internal static readonly Color Gold = new("f0cc79");
    internal static readonly Color Mint = new("73e1c1");
    internal static readonly Color Ink = new("edf4fa");
    internal static readonly Color Muted = new("afc5d7");
    private readonly CanvasLayer layer = new() { Layer = 95 };
    private readonly PanelContainer panel = new();
    private readonly Button close;
    private readonly Theme theme;
    private Vector2 last;
    internal string Locale { get; }
    internal Words Text { get; }
    internal VBoxContainer Body { get; } = Column();

    internal Sheet(SceneTree tree, string id, Key key, string locale, Action dismiss)
    {
        Locale = locale;
        Text = new Words(locale);
        var shade = new ColorRect
        {
            Name = "Aurora" + id, Color = new Color("030814b8"),
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, MouseFilter = Control.MouseFilterEnum.Stop
        };
        var fonts = new SystemFont
        {
            FontNames = ["Segoe UI", "Microsoft YaHei UI", "Microsoft JhengHei UI", "Yu Gothic UI", "Malgun Gothic", "Noto Sans"]
        };
        theme = new Theme { DefaultFont = fonts, DefaultFontSize = 18 };
        panel.Theme = theme;
        panel.AddThemeStyleboxOverride("panel", Box("121d2b", "416178", 18, 16));
        panel.MouseFilter = Control.MouseFilterEnum.Stop;
        tree.Root.AddChild(layer);
        layer.AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        shade.AddChild(panel);
        shade.GuiInput += input =>
        {
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click &&
                !panel.GetGlobalRect().HasPoint(click.GlobalPosition))
            {
                shade.AcceptEvent();
                dismiss();
            }
        };
        var stack = Column();
        panel.AddChild(stack);
        var header = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        header.AddThemeConstantOverride("separation", 14);
        header.AddChild(Caption("AURORA", Mint, 16, false));
        var title = Caption(Text["title"], Gold, 24);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(title);
        header.AddChild(Caption(key.ToString(), Muted, 16, false));
        close = ActionButton("CloseFeature", dismiss);
        close.Text = Text["close"];
        header.AddChild(close);
        stack.AddChild(header);
        stack.AddChild(new HSeparator());
        var scroll = new ScrollContainer
        {
            Name = "Content", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, FollowFocus = true
        };
        stack.AddChild(scroll);
        scroll.AddChild(Body);
        Layout();
    }

    internal void Layout()
    {
        var size = layer.GetViewport().GetVisibleRect().Size;
        float width = Math.Max(260, Math.Min(840, size.X - 36));
        float height = Math.Max(200, Math.Min(710, size.Y - 36));
        if (size != last)
        {
            last = size;
            theme.DefaultFontSize = size.X < 760 ? 16 : 18;
        }
        // Text can wrap at its pre-layout width for one frame. Re-evaluate
        // the final minimum as fonts settle, even without a viewport resize.
        var chrome = panel.GetCombinedMinimumSize();
        var preferred = chrome.Y + Body.GetCombinedMinimumSize().Y + 8;
        height = Math.Min(height, Math.Max(200, MathF.Ceiling(preferred)));
        var target = new Vector2(width, height).Max(chrome);
        if (panel.Size != target) panel.Size = target;
        var position = ((size - panel.Size) * 0.5f).Floor();
        if (panel.Position != position) panel.Position = position;
    }

    internal void Close()
    {
        if (!GodotObject.IsInstanceValid(layer) || layer.IsQueuedForDeletion()) return;
        layer.Hide();
        layer.QueueFree();
    }

    internal void Focus() => close.GrabFocus();

    private static StyleBoxFlat Box(string fill, string line, int x, int y)
    {
        var box = new StyleBoxFlat
        {
            BgColor = new Color(fill), BorderColor = new Color(line),
            ContentMarginLeft = x, ContentMarginRight = x, ContentMarginTop = y, ContentMarginBottom = y
        };
        box.SetCornerRadiusAll(8);
        box.SetBorderWidthAll(1);
        return box;
    }

    internal static VBoxContainer Column()
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 10);
        return box;
    }

    internal VBoxContainer Card()
    {
        var surface = new PanelContainer();
        surface.AddThemeStyleboxOverride("panel", Box("1b2b3c", "2f465b", 14, 12));
        Body.AddChild(surface);
        var box = Column();
        surface.AddChild(box);
        return box;
    }

    internal static Label Caption(string text, Color? color = null, int size = 0, bool wrap = true)
    {
        var label = new Label
        {
            Text = text, VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off
        };
        label.AddThemeColorOverride("font_color", color ?? Ink);
        if (size > 0) label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    internal static Button ActionButton(string name, Action action)
    {
        var button = new Button
        {
            Name = name, CustomMinimumSize = new Vector2(0, 42),
            AutowrapMode = name == "CloseFeature" ? TextServer.AutowrapMode.Off : TextServer.AutowrapMode.WordSmart
        };
        button.AddThemeStyleboxOverride("normal", Box("184c52", "38787a", 14, 7));
        button.AddThemeStyleboxOverride("hover", Box("235e65", "78d3c4", 14, 7));
        button.AddThemeStyleboxOverride("pressed", Box("143743", "e7ca84", 14, 7));
        button.AddThemeStyleboxOverride("disabled", Box("1a2736", "314154", 14, 7));
        button.AddThemeStyleboxOverride("focus", Box("00000000", "f0cc79", 2, 2));
        button.AddThemeColorOverride("font_color", Ink);
        button.AddThemeColorOverride("font_disabled_color", Muted);
        button.Pressed += () => { if (!button.Disabled) action(); };
        return button;
    }

    internal static void InputField(LineEdit edit)
    {
        edit.AddThemeStyleboxOverride("normal", Box("102032", "3a536a", 12, 7));
        edit.AddThemeStyleboxOverride("focus", Box("00000000", "f0cc79", 2, 2));
        edit.AddThemeColorOverride("font_color", Ink);
        edit.AddThemeColorOverride("font_placeholder_color", Muted);
        edit.AddThemeColorOverride("caret_color", Mint);
    }

    internal static OptionButton Choice(string name)
    {
        var select = new OptionButton
        {
            Name = name, FitToLongestItem = false, ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            CustomMinimumSize = new Vector2(0, 42), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        select.AddThemeStyleboxOverride("normal", Box("102638", "3a536a", 12, 7));
        select.AddThemeStyleboxOverride("hover", Box("203d4d", "78d3c4", 12, 7));
        select.AddThemeStyleboxOverride("pressed", Box("143743", "e7ca84", 12, 7));
        select.AddThemeStyleboxOverride("focus", Box("00000000", "f0cc79", 2, 2));
        select.AddThemeColorOverride("font_color", Ink);
        return select;
    }
}
