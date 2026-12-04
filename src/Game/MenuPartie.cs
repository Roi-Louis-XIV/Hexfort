using System;
using Godot;
using Hexfort.Sim;

namespace Hexfort.Game;

/// <summary>Réglages choisis dans le menu de création de partie.</summary>
public sealed class GameSettings
{
    public int MapSizeCells = 256;
    public bool FogOfWar = true;
    public ulong Seed = 12345;
}

/// <summary>
/// Menu de création de partie : taille de la carte carrée, brouillard de guerre oui / non, graine de la carte.
/// En multijoueur, c'est l'hôte qui le remplira et ces réglages seront envoyés à tous les joueurs.
/// </summary>
public partial class MenuPartie : CanvasLayer
{
    public event Action<GameSettings> Lancer;
    public event Action Options;

    private readonly GameData _data;
    private readonly GameSettings _defaut;
    private OptionButton _taille;
    private CheckBox _brouillard;
    private LineEdit _graine;

    public MenuPartie(GameData data, GameSettings previous)
    {
        _data = data;
        _defaut = previous;
    }

    public override void _Ready()
    {
        var fond = new ColorRect { Color = new Color(0.08f, 0.09f, 0.12f, 0.92f) };
        fond.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(fond);

        var boite = new VBoxContainer();
        boite.SetAnchorsPreset(Control.LayoutPreset.Center);
        boite.OffsetLeft = -220; boite.OffsetRight = 220; boite.OffsetTop = -190; boite.OffsetBottom = 190;
        boite.AddThemeConstantOverride("separation", 14);
        AddChild(boite);

        boite.AddChild(Titre(Textes.T("menu_titre"), 54));
        boite.AddChild(Titre(Textes.T("menu_sous_titre"), 22));

        boite.AddChild(new Label { Text = Textes.T("menu_taille") });
        _taille = new OptionButton();
        for (int k = 0; k < _data.MapSizes.Count; k++)
        {
            _taille.AddItem(Textes.T("carte_" + _data.MapSizes[k].Id), k);
            if (_data.MapSizes[k].Cells == _defaut.MapSizeCells) _taille.Select(k);
        }
        boite.AddChild(_taille);

        _brouillard = new CheckBox { Text = Textes.T("menu_brouillard"), ButtonPressed = _defaut.FogOfWar };
        boite.AddChild(_brouillard);

        boite.AddChild(new Label { Text = Textes.T("menu_graine") });
        _graine = new LineEdit { Text = "" };
        boite.AddChild(_graine);

        var lancer = new Button { Text = Textes.T("menu_lancer"), CustomMinimumSize = new Vector2(0, 48) };
        lancer.Pressed += OnLancer;
        boite.AddChild(lancer);

        var options = new Button { Text = Textes.T("menu_options") };
        options.Pressed += () => Options?.Invoke();
        boite.AddChild(options);
    }

    private static Label Titre(string texte, int taille)
    {
        var l = new Label { Text = texte, HorizontalAlignment = HorizontalAlignment.Center };
        l.AddThemeFontSizeOverride("font_size", taille);
        return l;
    }

    private void OnLancer()
    {
        var s = new GameSettings
        {
            MapSizeCells = _data.MapSizes[Mathf.Max(0, _taille.Selected)].Cells,
            FogOfWar = _brouillard.ButtonPressed,
            // Graine : un nombre tapé par le joueur, sinon tirée au hasard (l'affichage peut utiliser du hasard ;
            // la simulation, elle, ne dépend que de cette graine).
            Seed = ulong.TryParse(_graine.Text.Trim(), out ulong g) && g != 0 ? g : (ulong)(Time.GetTicksUsec() | 1),
        };
        Lancer?.Invoke(s);
    }
}
