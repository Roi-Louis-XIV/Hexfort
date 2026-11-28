using Godot;

namespace Hexfort.Game;

/// <summary>Interface minimale du prototype : informations, aide des touches, message de fin, cadre de sélection.</summary>
public partial class Hud : CanvasLayer
{
    public Label Info { get; private set; }
    public Label Help { get; private set; }
    public Label Banner { get; private set; }
    public Label Panel { get; private set; }   // bâtiment sélectionné ou recherches
    public Label Event { get; private set; }   // dernier message (refus, recherche terminée…)
    public SelectionBox Selection { get; private set; }

    public override void _Ready()
    {
        Selection = new SelectionBox();
        AddChild(Selection);

        Info = MakeLabel(16);
        Info.Position = new Vector2(12f, 10f);
        AddChild(Info);

        Help = MakeLabel(13);
        Help.AnchorTop = 1f;
        Help.AnchorBottom = 1f;
        Help.OffsetLeft = 12f;
        Help.OffsetTop = -205f;
        Help.OffsetBottom = -155f;
        AddChild(Help);

        Panel = MakeLabel(15);
        Panel.AnchorLeft = 1f;
        Panel.AnchorRight = 1f;
        Panel.OffsetLeft = -620f;
        Panel.OffsetTop = 10f;
        AddChild(Panel);

        Event = MakeLabel(20);
        Event.AnchorLeft = 0.5f;
        Event.AnchorRight = 0.5f;
        Event.OffsetLeft = -300f;
        Event.OffsetTop = 60f;
        AddChild(Event);

        Banner = MakeLabel(34);
        Banner.SetAnchorsPreset(Control.LayoutPreset.Center);
        Banner.HorizontalAlignment = HorizontalAlignment.Center;
        Banner.GrowHorizontal = Control.GrowDirection.Both;
        Banner.GrowVertical = Control.GrowDirection.Both;
        AddChild(Banner);
    }

    private static Label MakeLabel(int fontSize)
    {
        var label = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", Colors.White);
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", 6);
        return label;
    }
}

/// <summary>Rectangle de sélection dessiné pendant un glisser à la souris.</summary>
public partial class SelectionBox : Control
{
    public bool Active;
    public Vector2 From;
    public Vector2 To;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        if (!Active) return;
        Rect2 rect = new Rect2(From, To - From).Abs();
        DrawRect(rect, new Color(0.45f, 1f, 0.35f, 0.12f), true);
        DrawRect(rect, new Color(0.45f, 1f, 0.35f, 0.9f), false, 1.5f);
    }
}
