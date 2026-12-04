using System;
using System.Collections.Generic;
using Godot;

namespace Hexfort.Game;

/// <summary>Options : attribution des raccourcis clavier. Clic sur une touche, puis appui sur la nouvelle touche.</summary>
public partial class MenuOptions : CanvasLayer
{
    public event Action Fermer;

    private readonly Dictionary<string, Button> _boutons = new Dictionary<string, Button>();
    private string _enAttente;
    private Label _consigne;

    public override void _Ready()
    {
        Layer = 20;
        var fond = new ColorRect { Color = new Color(0.06f, 0.07f, 0.1f, 0.95f) };
        fond.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(fond);

        var boite = new VBoxContainer();
        boite.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        boite.OffsetLeft = 80; boite.OffsetRight = -80; boite.OffsetTop = 40; boite.OffsetBottom = -40;
        boite.AddThemeConstantOverride("separation", 10);
        AddChild(boite);

        var titre = new Label { Text = Textes.T("options_titre"), HorizontalAlignment = HorizontalAlignment.Center };
        titre.AddThemeFontSizeOverride("font_size", 30);
        boite.AddChild(titre);
        _consigne = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Center };
        boite.AddChild(_consigne);

        var defilement = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        boite.AddChild(defilement);
        var grille = new GridContainer { Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        grille.AddThemeConstantOverride("h_separation", 30);
        defilement.AddChild(grille);
        foreach (string action in Raccourcis.Actions)
        {
            grille.AddChild(new Label { Text = Textes.T("touche_" + action), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
            var b = new Button { Text = Raccourcis.Nom(action), CustomMinimumSize = new Vector2(160, 0) };
            string a = action;
            b.Pressed += () => { _enAttente = a; _consigne.Text = Textes.T("options_attente"); b.Text = "…"; };
            grille.AddChild(b);
            _boutons[action] = b;
        }

        var bas = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        bas.AddThemeConstantOverride("separation", 20);
        var reinit = new Button { Text = Textes.T("options_reinitialiser") };
        reinit.Pressed += () => { Raccourcis.Reinitialiser(); Rafraichir(); };
        var fermer = new Button { Text = Textes.T("options_fermer") };
        fermer.Pressed += () => Fermer?.Invoke();
        bas.AddChild(reinit);
        bas.AddChild(fermer);
        boite.AddChild(bas);
    }

    public override void _Input(InputEvent e)
    {
        if (_enAttente == null || e is not InputEventKey k || !k.Pressed || k.Echo) return;
        if (k.PhysicalKeycode != Key.Escape) Raccourcis.Attribuer(_enAttente, k.PhysicalKeycode);
        _enAttente = null;
        _consigne.Text = "";
        Rafraichir();
        GetViewport().SetInputAsHandled();
    }

    private void Rafraichir()
    {
        foreach (var kv in _boutons) kv.Value.Text = Raccourcis.Nom(kv.Key);
    }
}
