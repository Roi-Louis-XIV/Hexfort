using System.Collections.Generic;
using Godot;
using Hexfort.Sim;

namespace Hexfort.Game;

/// <summary>
/// Barre de commandes en bas de l'écran : toutes les actions sont cliquables (les raccourcis clavier ne sont qu'un plus).
/// Ligne du haut : boutons du contexte (bâtiments à poser, fortifications, unités à produire, recherches) ;
/// ligne du bas : actions générales. Les infobulles donnent le coût et la touche.
/// </summary>
public partial class BarreCommandes : CanvasLayer
{
    private readonly Main _main;
    private HFlowContainer _contexte;
    private string _signature = "";
    private double _prochainRafraichissement;

    public BarreCommandes(Main main) { _main = main; }

    public override void _Ready()
    {
        var panneau = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop };
        panneau.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
        panneau.OffsetTop = -150;
        AddChild(panneau);
        var colonne = new VBoxContainer();
        panneau.AddChild(colonne);

        _contexte = new HFlowContainer { CustomMinimumSize = new Vector2(0, 90) };
        colonne.AddChild(_contexte);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 6);
        colonne.AddChild(actions);
        actions.AddChild(Bouton("barre_murs", "fortifications", _main.ToggleWallMode));
        actions.AddChild(Bouton("barre_batiments", "batiments", _main.TogglePlaceMode));
        actions.AddChild(Bouton("barre_recherches", "recherches", _main.ToggleResearch));
        actions.AddChild(Bouton("barre_age", "age_suivant", _main.AdvanceAge));
        actions.AddChild(Bouton("barre_portes", "portes", _main.ToggleGates));
        actions.AddChild(Bouton("barre_posture", "posture", _main.CycleStance));
        actions.AddChild(Bouton("barre_formation", "formation", _main.CycleFormation));
        actions.AddChild(Bouton("barre_options", "options", _main.OpenOptions));
        actions.AddChild(Bouton("barre_menu", "menu", _main.ShowMenu));
    }

    private static Button Bouton(string texte, string action, System.Action quoi)
    {
        var b = new Button { Text = Textes.T(texte), TooltipText = Textes.T("infobulle", Textes.T(texte), Raccourcis.Nom(action)), FocusMode = Control.FocusModeEnum.None };
        b.Pressed += quoi;
        return b;
    }

    public override void _Process(double delta)
    {
        _prochainRafraichissement -= delta;
        if (_prochainRafraichissement > 0) return;
        _prochainRafraichissement = 0.25;
        Simulation sim = _main.Sim;
        if (sim == null) return;
        GameData data = sim.Data;

        // On ne reconstruit les boutons que si le contexte a changé.
        string signature = $"{_main.WallMode}|{_main.PlaceMode}|{_main.ResearchOpen}|{_main.SelectedBuildingIndex}|{sim.Age}|{sim.ActiveTech}|{_main.ResearchPage}|{TechsDone(sim)}";
        if (signature == _signature) return;
        _signature = signature;
        foreach (Node n in _contexte.GetChildren()) n.QueueFree();

        if (_main.WallMode)
        {
            for (int f = 0; f < data.Forts.Count; f++)
            {
                FortType ft = data.Forts[f];
                int index = f;
                var b = Petit(ft.Name, Textes.T("infobulle_cout", ft.Name, Textes.Cout(ft.Cost)), () => _main.SelectFortType(index));
                b.Disabled = !sim.IsFortUnlocked(f);
                _contexte.AddChild(b);
            }
        }
        else if (_main.PlaceMode)
        {
            for (int t = 0; t < data.Buildings.Count; t++)
            {
                BuildingType bt = data.Buildings[t];
                if (bt.Cost[0] == null) continue;
                int index = t;
                var b = Petit(bt.Name, Textes.T("infobulle_cout", bt.Name, Textes.Cout(sim.BuildingCost(t))), () => _main.SelectPlaceType(index));
                b.Disabled = !sim.IsBuildingUnlocked(t);
                _contexte.AddChild(b);
            }
        }
        else if (_main.ResearchOpen)
        {
            _contexte.AddChild(Petit(Textes.T("page_prec"), "", () => _main.ChangeResearchPage(-1)));
            List<int> list = _main.ResearchList();
            for (int s = 0; s < 9; s++)
            {
                int k = _main.ResearchPage * 9 + s;
                if (k >= list.Count) break;
                TechDef t = data.Techs[list[k]];
                int tech = t.Index;
                var b = Petit(t.Name, Textes.T("infobulle_cout", t.Effect, Textes.T("cout_pr", sim.TechCost(tech))), () => _main.StartResearch(tech));
                b.Disabled = !sim.CanResearch(tech);
                _contexte.AddChild(b);
            }
            _contexte.AddChild(Petit(Textes.T("page_suiv"), "", () => _main.ChangeResearchPage(1)));
        }
        else if (_main.SelectedBuildingIndex >= 0 && _main.SelectedBuildingIndex < sim.Buildings.Count)
        {
            Building bld = sim.Buildings[_main.SelectedBuildingIndex];
            if (!bld.Alive || !bld.Built) return;
            foreach (int kind in data.Buildings[bld.Type].Produces)
            {
                UnitDef def = UnitDefs.All[kind];
                int k = kind;
                var b = Petit(def.Name, Textes.T("infobulle_cout", def.Name, Textes.Cout(sim.UnitCost(kind))),
                              () => _main.Train(k, Input.IsKeyPressed(Key.Shift) ? 5 : 1));
                b.Disabled = !sim.IsUnitUnlocked(kind);
                _contexte.AddChild(b);
            }
        }
    }

    private static int TechsDone(Simulation sim)
    {
        int n = 0;
        foreach (byte s in sim.TechState) if (s == Simulation.TechDone) n++;
        return n;
    }

    private static Button Petit(string texte, string infobulle, System.Action quoi)
    {
        var b = new Button { Text = texte, TooltipText = infobulle, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(110, 38) };
        b.Pressed += quoi;
        return b;
    }
}
