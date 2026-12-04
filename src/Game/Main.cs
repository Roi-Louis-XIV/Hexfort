using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Hexfort.Sim;

namespace Hexfort.Game;

/// <summary>
/// Point d'entrée du prototype : fait avancer la simulation à 20 ticks par seconde,
/// transforme les actions du joueur en commandes, et met à jour l'affichage.
/// </summary>
public partial class Main : Node3D
{
    private const double TickSeconds = 1.0 / Simulation.TicksPerSecond;
    private const int MaxTicksPerFrame = 5;
    private const ulong Seed = 20261128;

    private Simulation _sim;
    private GameData _data;
    private FogOfWar _fog;
    private GameSettings _settings;
    private bool _inMenu;
    private bool _paused;      // options ouvertes : la partie est en pause
    private BarreCommandes _barre;

    // ------------------------------------------------------------------ Accès pour la barre de commandes
    public Simulation Sim => _inMenu ? null : _sim;
    public bool WallMode => _buildMode;
    public bool PlaceMode => _placeMode;
    public bool ResearchOpen => _researchOpen;
    public int ResearchPage => _researchPage;
    public int SelectedBuildingIndex => _selectedBuilding;

    public void ToggleWallMode()
    {
        _buildMode = !_buildMode;
        _placeMode = false;
        _researchOpen = false;
        CancelBuildDrag();
        _hud.Selection.Active = false;
    }

    public void TogglePlaceMode()
    {
        _placeMode = !_placeMode;
        _buildMode = false;
        _researchOpen = false;
        CancelBuildDrag();
    }

    public void SelectPlaceType(int type) { _placeType = type; _placeMode = true; _buildMode = false; }
    public void SelectFortType(int fort) { _fortType = fort; _buildMode = true; _placeMode = false; }

    public void ToggleResearch()
    {
        _researchOpen = !_researchOpen;
        _researchPage = 0;
        if (_researchOpen) { _buildMode = false; _placeMode = false; }
    }

    public void ChangeResearchPage(int delta) => _researchPage = Mathf.Max(0, _researchPage + delta);
    public void StartResearch(int tech) => _sim.Enqueue(new StartResearchCommand { Tech = tech });
    public List<int> ResearchList() { RefreshResearchList(); return _researchList; }
    public void AdvanceAge() => _sim.Enqueue(new AdvanceAgeCommand());
    public void ToggleGates() => _sim.Enqueue(new ToggleGatesCommand { Open = !_sim.GatesOpen });

    public void Train(int kind, int count)
    {
        if (_selectedBuilding >= 0) _sim.Enqueue(new TrainUnitsCommand { Building = _selectedBuilding, Kind = kind, Count = count });
    }

    public void CycleStance()
    {
        _stanceCycle = (byte)((_stanceCycle + 1) % 3);
        SelectedUnits(false, out int[] su, out int[] sg);
        _sim.Enqueue(new SetStanceCommand { Units = su, Generations = sg, Stance = _stanceCycle });
    }

    public void CycleFormation() => _formation = (byte)((_formation + 1) % 4);

    /// <summary>Options (raccourcis clavier). En partie, le jeu est en pause tant qu'elles sont ouvertes.</summary>
    public void OpenOptions()
    {
        _paused = true;
        var options = new MenuOptions();
        options.Fermer += () => { options.QueueFree(); _paused = false; };
        AddChild(options);
    }
    private int _frame;
    private RtsCamera _camera;
    private UnitRenderer _units;
    private WorldRenderer _world;
    private Hud _hud;

    private double _accumulator;
    private double _now;
    private double _tickMs;
    private readonly Stopwatch _stopwatch = new Stopwatch();

    private readonly List<int> _selected = new List<int>();
    private readonly List<int> _selectedGen = new List<int>();
    private readonly List<int>[] _groups = new List<int>[10];
    private readonly List<int>[] _groupsGen = new List<int>[10];

    private bool _buildMode;
    private bool _dragging;
    private Vector2 _dragStart;
    private int _buildStartCell = -1;
    private readonly List<int> _buildCells = new List<int>();

    // Bâtiments, production, recherche.
    private bool _placeMode;            // mode « poser un bâtiment »
    private int _placeType;             // index dans GameData.Buildings
    private int _selectedBuilding = -1; // index dans Simulation.Buildings
    private bool _researchOpen;
    private int _researchPage;
    private readonly List<int> _researchList = new List<int>();

    // Fortifications, postures, formations.
    private int _fortType;               // index dans GameData.Forts (mode B)
    private byte _formation;             // 0 libre, 1 ligne, 2 colonne, 3 carré
    private byte _stanceCycle;

    public override void _Ready()
    {
        ShowMenu();
    }

    /// <summary>Menu de création de partie (taille de la carte, brouillard de guerre, graine).</summary>
    public void ShowMenu()
    {
        foreach (Node child in GetChildren()) child.QueueFree();
        string dataDir = ProjectSettings.GlobalizePath("res://data");
        _data = GameData.Load(dataDir);
        Textes.Charger(dataDir);
        Raccourcis.Charger(dataDir);
        _settings ??= new GameSettings { MapSizeCells = _data.DefaultMapSize, FogOfWar = _data.FogOfWarDefault, Seed = Seed };
        _inMenu = true;
        var menu = new MenuPartie(_data, _settings);
        menu.Lancer += s => { _settings = s; StartNewGame(); };
        menu.Options += OpenOptions;
        AddChild(menu);
    }

    private void StartNewGame()
    {
        _inMenu = false;
        foreach (Node child in GetChildren()) child.QueueFree();
        _selected.Clear();
        _selectedGen.Clear();
        for (int g = 0; g < 10; g++) { _groups[g] = null; _groupsGen[g] = null; }
        _buildMode = false;
        _placeMode = false;
        _selectedBuilding = -1;
        _researchOpen = false;
        _dragging = false;
        _accumulator = 0;

        // Toutes les stats et tous les textes viennent du dossier data/.
        // TODO export : embarquer data/ dans le jeu exporté (aujourd'hui lu depuis le dossier du projet).
        string dataDir = ProjectSettings.GlobalizePath("res://data");
        _data = GameData.Load(dataDir);
        Textes.Charger(dataDir);
        Raccourcis.Charger(dataDir);
        _paused = false;
        _placeType = Mathf.Max(0, _data.BuildingIndexOf("maison"));
        _fortType = 0;
        for (int f = 0; f < _data.Forts.Count; f++) if (_data.Forts[f].Id == "palissade") _fortType = f;

        _sim = new Simulation(_settings.Seed, _data, _settings.MapSizeCells);

        _world = new WorldRenderer();
        AddChild(_world);
        _world.Build(_sim);

        _units = new UnitRenderer();
        AddChild(_units);

        _camera = new RtsCamera();
        _camera.SetPivot(new Vector3(_sim.CoreCenterXMm / 1000f, 0f, _sim.CoreCenterYMm / 1000f + 10f));
        AddChild(_camera);
        _camera.Configure(_sim.MapSize, _data.StrategicViewMeters);

        _fog = new FogOfWar(this, _sim.MapSize, _settings.FogOfWar);
        _fog.Update(_sim);

        _hud = new Hud();
        AddChild(_hud);
        _barre = new BarreCommandes(this);
        AddChild(_barre);
    }

    public override void _Process(double delta)
    {
        if (_inMenu || _sim == null || _paused) return;
        _now += delta;
        _accumulator += delta;
        int steps = 0;
        while (_accumulator >= TickSeconds && steps < MaxTicksPerFrame)
        {
            _stopwatch.Restart();
            _sim.Step();
            _stopwatch.Stop();
            _tickMs = _tickMs * 0.9 + _stopwatch.Elapsed.TotalMilliseconds * 0.1;
            _units.AddShots(_sim.Shots, _now);
            _accumulator -= TickSeconds;
            steps++;
        }
        // Si la simulation n'arrive pas à suivre, le jeu ralentit au lieu d'accumuler du retard.
        if (steps == MaxTicksPerFrame) _accumulator = 0;

        float alpha = (float)(_accumulator / TickSeconds);
        _world.Render(_sim);
        if (++_frame % 3 == 0) _fog.Update(_sim);
        _units.Render(_sim, alpha, _selected, _selectedGen, _now, _fog.Enabled ? _fog : null, _camera.Strategic);
        UpdateHud();
    }

    // ------------------------------------------------------------------ Entrées

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_inMenu || _sim == null || _paused) return;
        if (@event is InputEventMouseButton mouseButton) HandleMouseButton(mouseButton);
        else if (@event is InputEventMouseMotion motion) HandleMouseMotion(motion);
        else if (@event is InputEventKey key && key.Pressed && !key.Echo) HandleKey(key);
    }

    private void HandleMouseButton(InputEventMouseButton e)
    {
        if (e.ButtonIndex == MouseButton.WheelUp && e.Pressed) { _camera.Zoom(0.88f, e.Position); return; }
        if (e.ButtonIndex == MouseButton.WheelDown && e.Pressed) { _camera.Zoom(1.14f, e.Position); return; }

        if (e.ButtonIndex == MouseButton.Left)
        {
            if (e.Pressed && _placeMode)
            {
                PlaceBuildingAt(e.Position);
                return;
            }
            if (e.Pressed)
            {
                _dragging = true;
                _dragStart = e.Position;
                if (_buildMode)
                {
                    _buildStartCell = CellUnderMouse(e.Position);
                    UpdateBuildPreview(e.Position);
                }
                else
                {
                    _hud.Selection.Active = true;
                    _hud.Selection.From = e.Position;
                    _hud.Selection.To = e.Position;
                }
            }
            else if (_dragging)
            {
                _dragging = false;
                if (_buildMode) CommitWalls();
                else
                {
                    _hud.Selection.Active = false;
                    SelectInRect(_dragStart, e.Position);
                }
            }
        }
        else if (e.ButtonIndex == MouseButton.Right && e.Pressed)
        {
            if (_buildMode)
            {
                CancelBuildDrag();
                return;
            }
            IssueMoveOrder(e.Position, e.CtrlPressed);
        }
    }

    private void HandleMouseMotion(InputEventMouseMotion e)
    {
        if (_placeMode) { UpdatePlacePreview(e.Position); return; }
        if (!_dragging) return;
        if (_buildMode) UpdateBuildPreview(e.Position);
        else _hud.Selection.To = e.Position;
    }

    private void HandleKey(InputEventKey e)
    {
        Key physical = e.PhysicalKeycode;

        if (physical >= Key.Key1 && physical <= Key.Key9)
        {
            int g = (int)(physical - Key.Key0);
            if (e.AltPressed)
            {
                if (_researchOpen) StartResearchFromList(g - 1);
                else TrainFromSelectedBuilding(g - 1, e.ShiftPressed ? 5 : 1);
                return;
            }
            if (e.CtrlPressed)
            {
                _groups[g] = new List<int>(_selected);
                _groupsGen[g] = new List<int>(_selectedGen);
            }
            else if (_groups[g] != null)
            {
                _selected.Clear(); _selected.AddRange(_groups[g]);
                _selectedGen.Clear(); _selectedGen.AddRange(_groupsGen[g]);
            }
            return;
        }

        // Les raccourcis viennent de data/touches.json et des choix du joueur (Options).
        switch (Raccourcis.Action(physical))
        {
            case "fortifications": ToggleWallMode(); break;
            case "batiments": TogglePlaceMode(); break;
            case "annuler":
                if (_placeMode) { _placeMode = false; CancelBuildDrag(); }
                else if (_buildMode) { _buildMode = false; CancelBuildDrag(); }
                else if (_researchOpen) _researchOpen = false;
                else { _selected.Clear(); _selectedGen.Clear(); _selectedBuilding = -1; }
                break;
            case "batiment_precedent": CyclePlaceType(-1); break;
            case "batiment_suivant": CyclePlaceType(1); break;
            case "fortif_precedente": SelectFortType((_fortType + _data.Forts.Count - 1) % Mathf.Max(1, _data.Forts.Count)); break;
            case "fortif_suivante": SelectFortType((_fortType + 1) % Mathf.Max(1, _data.Forts.Count)); break;
            case "portes": ToggleGates(); break;
            case "posture": CycleStance(); break;
            case "formation": CycleFormation(); break;
            case "menu": ShowMenu(); break;
            case "options": OpenOptions(); break;
            case "page_precedente": ChangeResearchPage(-1); break;
            case "page_suivante": ChangeResearchPage(1); break;
            case "recherches": ToggleResearch(); break;
            case "age_suivant": AdvanceAge(); break;
            case "test_soldats": _sim.Enqueue(new SpawnUnitsCommand { Kind = UnitKind.ManAtArms, Count = e.ShiftPressed ? 50 : 10 }); break;
            case "test_archers": _sim.Enqueue(new SpawnUnitsCommand { Kind = UnitKind.Archer, Count = e.ShiftPressed ? 50 : 10 }); break;
            case "test_paysans": _sim.Enqueue(new SpawnUnitsCommand { Kind = UnitKind.Peasant, Count = e.ShiftPressed ? 25 : 5 }); break;
            case "test_ressources": _sim.Enqueue(new AddResourcesCommand { Amount = 1000, ResearchPoints = 1000 }); break;
            case "paysans_inactifs": SelectAllOfKind(UnitKind.Peasant, idleOnly: true); break;
            case "vague_suivante": _sim.Enqueue(new NextWaveCommand()); break;
            case "vagues_plus": _sim.Enqueue(new SetWaveScaleCommand { Percent = _sim.WaveScalePercent * 2 }); break;
            case "vagues_moins": _sim.Enqueue(new SetWaveScaleCommand { Percent = _sim.WaveScalePercent / 2 }); break;
            case "test_perf": _sim.Enqueue(new BenchmarkCommand { EnemyCount = 20000 }); break;
            case "recommencer": if (e.CtrlPressed || _sim.GameOver) StartNewGame(); break;
        }
    }

    // ------------------------------------------------------------------ Sélection et ordres

    private void SelectInRect(Vector2 a, Vector2 b)
    {
        _selected.Clear();
        _selectedGen.Clear();
        Camera3D cam = _camera.Camera;
        Rect2 rect = new Rect2(a, b - a).Abs();
        bool click = rect.Size.X < 6f && rect.Size.Y < 6f;

        int best = -1;
        float bestDist = 28f;
        for (int i = 0; i < _sim.HighWater; i++)
        {
            if (!_sim.Alive[i] || UnitDefs.All[_sim.Kind[i]].Team != Teams.Player) continue;
            var world = new Vector3(_sim.X[i] / 1000f, 0.5f, _sim.Y[i] / 1000f);
            if (cam.IsPositionBehind(world)) continue;
            Vector2 screen = cam.UnprojectPosition(world);
            if (click)
            {
                float d = screen.DistanceTo(b);
                if (d < bestDist) { bestDist = d; best = i; }
            }
            else if (rect.HasPoint(screen))
            {
                _selected.Add(i);
                _selectedGen.Add(_sim.Generation[i]);
            }
        }
        if (click && best >= 0)
        {
            _selected.Add(best);
            _selectedGen.Add(_sim.Generation[best]);
        }
        // Un clic sans unité dessous sélectionne le bâtiment visé (pour produire des unités).
        if (click && best < 0)
        {
            int cell = CellUnderMouse(b);
            _selectedBuilding = cell >= 0 ? _sim.Grid.BuildingAt[cell] : -1;
        }
        else _selectedBuilding = -1;
    }

    // ------------------------------------------------------------------ Bâtiments, production, recherche

    private void CyclePlaceType(int step)
    {
        int n = _data.Buildings.Count;
        for (int k = 0; k < n; k++)
        {
            _placeType = (_placeType + step + n) % n;
            if (_data.Buildings[_placeType].Cost[0] != null) return; // on saute ce qui ne se construit pas (centre-ville)
        }
    }

    private void PlaceTopLeft(Vector2 screenPos, out int x, out int y)
    {
        int cell = CellUnderMouse(screenPos);
        int size = _data.Buildings[_placeType].SizeCells;
        x = cell >= 0 ? _sim.Grid.CellX(cell) - size / 2 : -1;
        y = cell >= 0 ? _sim.Grid.CellY(cell) - size / 2 : -1;
    }

    private void UpdatePlacePreview(Vector2 screenPos)
    {
        _buildCells.Clear();
        PlaceTopLeft(screenPos, out int x0, out int y0);
        int size = _data.Buildings[_placeType].SizeCells;
        if (x0 >= 0)
            for (int dy = 0; dy < size; dy++)
            for (int dx = 0; dx < size; dx++)
                if (_sim.Grid.InBounds(x0 + dx, y0 + dy)) _buildCells.Add(_sim.Grid.Index(x0 + dx, y0 + dy));
        _world.SetGhost(_sim.Grid, _buildCells);
    }

    private void PlaceBuildingAt(Vector2 screenPos)
    {
        PlaceTopLeft(screenPos, out int x, out int y);
        if (x < 0) return;
        // Les paysans sélectionnés partent aussitôt sur le chantier (sans paysan, il n'avance pas).
        SelectedPeasants(out int[] units, out int[] gens);
        _sim.Enqueue(new PlaceBuildingCommand { BuildingType = _placeType, CellX = x, CellY = y, Builders = units, BuilderGenerations = gens });
    }

    private void SelectedPeasants(out int[] units, out int[] gens)
    {
        var u = new List<int>();
        var g = new List<int>();
        for (int k = 0; k < _selected.Count; k++)
        {
            int i = _selected[k];
            if (_sim.IsValidPlayerUnit(i, _selectedGen[k]) && UnitDefs.All[_sim.Kind[i]].Builder) { u.Add(i); g.Add(_selectedGen[k]); }
        }
        units = u.ToArray();
        gens = g.ToArray();
    }

    private void TrainFromSelectedBuilding(int slot, int count)
    {
        if (_selectedBuilding < 0 || _selectedBuilding >= _sim.Buildings.Count) return;
        Building b = _sim.Buildings[_selectedBuilding];
        int[] produces = _data.Buildings[b.Type].Produces;
        if (slot < 0 || slot >= produces.Length) return;
        _sim.Enqueue(new TrainUnitsCommand { Building = _selectedBuilding, Kind = produces[slot], Count = count });
    }

    /// <summary>Recherches proposées : pas encore faites, âge atteint, prérequis faits ; triées par âge puis par ordre du fichier.</summary>
    private void RefreshResearchList()
    {
        _researchList.Clear();
        for (int age = 1; age <= _sim.Age; age++)
            for (int t = 0; t < _data.Techs.Count; t++)
            {
                TechDef def = _data.Techs[t];
                if (def.Age == age && _sim.TechState[t] == Simulation.TechNone && _sim.IsTechDone(def.RequiresIndex)) _researchList.Add(t);
            }
        int pages = Mathf.Max(1, (_researchList.Count + 8) / 9);
        _researchPage = Mathf.Clamp(_researchPage, 0, pages - 1);
    }

    private void StartResearchFromList(int slot)
    {
        RefreshResearchList();
        int k = _researchPage * 9 + slot;
        if (slot < 0 || k >= _researchList.Count) return;
        _sim.Enqueue(new StartResearchCommand { Tech = _researchList[k] });
    }

    /// <summary>
    /// Clic droit : sur une ressource, les paysans sélectionnés vont la récolter (les soldats s'y rendent) ;
    /// ailleurs, toute la sélection se déplace.
    /// </summary>
    private void IssueMoveOrder(Vector2 screenPos, bool charge)
    {
        if (!_camera.ScreenToGround(screenPos, out Vector3 hit)) return;
        int cell = CellUnderMouse(screenPos);
        // Bâtiment sélectionné, aucune unité : clic droit = point de ralliement.
        if (_selected.Count == 0)
        {
            if (_selectedBuilding >= 0)
                _sim.Enqueue(new SetRallyCommand { Building = _selectedBuilding, XMm = (int)(hit.X * 1000f), YMm = (int)(hit.Z * 1000f) });
            return;
        }
        if (cell >= 0 && _sim.Grid.Cells[cell] == CellType.Site)
        {
            SelectedPeasants(out int[] su, out int[] sg);
            if (su.Length > 0) { _sim.Enqueue(new ConstructSitesCommand { Units = su, Generations = sg, Cell = cell }); return; }
        }
        bool peasantsBusy = false; // paysans déjà envoyés cultiver, construire ou réparer : ils ne reçoivent pas d'ordre de marche
        int targetBuilding = cell >= 0 ? _sim.Grid.BuildingAt[cell] : -1;
        if (targetBuilding >= 0 && targetBuilding < _sim.Buildings.Count && _sim.Buildings[targetBuilding].Built)
        {
            BuildingType tbt = _data.Buildings[_sim.Buildings[targetBuilding].Type];
            SelectedPeasants(out int[] pu, out int[] pg);
            // Paysans sur une ferme : ils la cultivent.
            if (tbt.FarmStock > 0 && pu.Length > 0 && _sim.Buildings[targetBuilding].Hp >= _sim.Buildings[targetBuilding].MaxHp)
            {
                _sim.Enqueue(new HarvestCommand { Units = pu, Generations = pg, Cell = cell });
                peasantsBusy = true;
            }
            // Soldats sur une tour : ils s'y postent.
            if (tbt.PostSlots > 0)
            {
                SelectedUnits(false, out int[] gu, out int[] gg);
                _sim.Enqueue(new GarrisonCommand { Units = gu, Generations = gg, Building = targetBuilding });
                return;
            }
        }

        var movers = new List<int>();
        var moversGen = new List<int>();
        var harvesters = new List<int>();
        var harvestersGen = new List<int>();
        bool onResource = cell >= 0 && _sim.Grid.IsResource(cell);

        // Clic droit sur un chantier ou un bâtiment abîmé : les paysans sélectionnés vont le construire ou le réparer.
        int site = cell >= 0 ? _sim.Grid.BuildingAt[cell] : -1;
        if (site >= 0 && site < _sim.Buildings.Count)
        {
            Building target = _sim.Buildings[site];
            SelectedPeasants(out int[] builders, out int[] builderGens);
            if (builders.Length > 0 && (!target.Built || target.Hp < target.MaxHp))
            {
                _sim.Enqueue(new ConstructCommand { Units = builders, Generations = builderGens, Building = site });
                peasantsBusy = true;
            }
        }
        for (int k = 0; k < _selected.Count; k++)
        {
            int i = _selected[k];
            if (!_sim.IsValidPlayerUnit(i, _selectedGen[k])) continue;
            if (peasantsBusy && UnitDefs.All[_sim.Kind[i]].Builder) continue;
            if (onResource && _sim.Kind[i] == (byte)UnitKind.Peasant)
            {
                harvesters.Add(i);
                harvestersGen.Add(_selectedGen[k]);
            }
            else
            {
                movers.Add(i);
                moversGen.Add(_selectedGen[k]);
            }
        }

        if (harvesters.Count > 0)
        {
            _sim.Enqueue(new HarvestCommand { Units = harvesters.ToArray(), Generations = harvestersGen.ToArray(), Cell = cell });
        }
        if (movers.Count > 0)
        {
            _sim.Enqueue(new MoveCommand
            {
                Units = movers.ToArray(),
                Generations = moversGen.ToArray(),
                TargetXMm = (int)(hit.X * 1000f),
                TargetYMm = (int)(hit.Z * 1000f),
                AttackMove = charge,   // Ctrl + clic droit : charge
                Formation = _formation,
            });
        }
    }

    /// <summary>Sélectionne toutes les unités d'un type (par exemple les paysans inactifs).</summary>
    private void SelectAllOfKind(UnitKind kind, bool idleOnly)
    {
        _selected.Clear();
        _selectedGen.Clear();
        for (int i = 0; i < _sim.HighWater; i++)
        {
            if (!_sim.Alive[i] || _sim.Kind[i] != (byte)kind) continue;
            if (idleOnly && _sim.WorkState[i] != 0) continue;
            _selected.Add(i);
            _selectedGen.Add(_sim.Generation[i]);
        }
    }

    // ------------------------------------------------------------------ Construction de murs

    private int CellUnderMouse(Vector2 screenPos)
    {
        if (!_camera.ScreenToGround(screenPos, out Vector3 hit)) return -1;
        int cx = (int)Mathf.Floor(hit.X);
        int cy = (int)Mathf.Floor(hit.Z);
        if (!_sim.Grid.InBounds(cx, cy)) return -1;
        return _sim.Grid.Index(cx, cy);
    }

    private void UpdateBuildPreview(Vector2 screenPos)
    {
        _buildCells.Clear();
        int end = CellUnderMouse(screenPos);
        if (_buildStartCell >= 0 && end >= 0) WallLine(_buildStartCell, end, _buildCells);
        _world.SetGhost(_sim.Grid, _buildCells);
    }

    /// <summary>Mode B : glisser pose une ligne de chantiers du type choisi (F5/F6) ; avec Ctrl, améliore les murs tracés.</summary>
    private void CommitWalls()
    {
        if (_buildCells.Count > 0)
        {
            if (Input.IsKeyPressed(Key.Ctrl)) _sim.Enqueue(new UpgradeWallsCommand { Cells = _buildCells.ToArray() });
            else
            {
                SelectedPeasants(out int[] units, out int[] gens);
                _sim.Enqueue(new BuildFortCommand { FortType = _fortType, Cells = _buildCells.ToArray(), Builders = units, BuilderGenerations = gens });
            }
        }
        CancelBuildDrag();
    }

    private void SelectedUnits(bool buildersOnly, out int[] units, out int[] gens)
    {
        var u = new List<int>();
        var g = new List<int>();
        for (int k = 0; k < _selected.Count; k++)
        {
            int i = _selected[k];
            if (!_sim.IsValidPlayerUnit(i, _selectedGen[k])) continue;
            if (buildersOnly && !UnitDefs.All[_sim.Kind[i]].Builder) continue;
            u.Add(i); g.Add(_selectedGen[k]);
        }
        units = u.ToArray();
        gens = g.ToArray();
    }

    private void CancelBuildDrag()
    {
        _dragging = false;
        _buildStartCell = -1;
        _buildCells.Clear();
        _world.SetGhost(_sim.Grid, _buildCells);
    }

    /// <summary>
    /// Ligne de cases « 4-connexe » : à chaque pas en diagonale on ajoute une case,
    /// pour qu'un mur en biais n'ait aucun trou par où la horde pourrait passer.
    /// </summary>
    private void WallLine(int from, int to, List<int> cells)
    {
        Grid g = _sim.Grid;
        int x0 = g.CellX(from), y0 = g.CellY(from);
        int x1 = g.CellX(to), y1 = g.CellY(to);
        int dx = Mathf.Abs(x1 - x0), dy = -Mathf.Abs(y1 - y0);
        int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;
        int x = x0, y = y0;
        cells.Add(g.Index(x, y));
        int guard = 0;
        while ((x != x1 || y != y1) && guard++ < 2000)
        {
            int e2 = 2 * err;
            if (e2 >= dy && x != x1)
            {
                err += dy; x += sx;
                cells.Add(g.Index(x, y));
            }
            else if (e2 <= dx && y != y1)
            {
                err += dx; y += sy;
                cells.Add(g.Index(x, y));
            }
            else if (x != x1)
            {
                err += dy; x += sx;
                cells.Add(g.Index(x, y));
            }
            else
            {
                err += dx; y += sy;
                cells.Add(g.Index(x, y));
            }
        }
    }

    // ------------------------------------------------------------------ Interface

    private void UpdateHud()
    {
        int secondsToWave = Mathf.Max(0, _sim.TicksUntilNextWave / Simulation.TicksPerSecond);
        string lastWave = _sim.Wave > 0 ? Textes.T("hud_derniere_vague_detail", _sim.LastWaveSize, _sim.LastWaveSides) : Textes.T("hud_aucune");
        long[] res = _sim.Resources;
        string ageName = _sim.Age - 1 < _data.Ages.Length ? _data.Ages[_sim.Age - 1].Name : "";
        string ageProgress = _sim.AgeRemainingTicks > 0 ? Textes.T("hud_age_en_cours", _sim.AgeRemainingTicks / Simulation.TicksPerSecond) : "";
        string research = _sim.ActiveTech >= 0
            ? Textes.T("hud_recherche_en_cours", _data.Techs[_sim.ActiveTech].Name, _sim.ResearchRemainingTicks / Simulation.TicksPerSecond)
            : "";
        string mode = _placeMode
            ? Textes.T("mode_batiment", _data.Buildings[_placeType].Name, Textes.Cout(_sim.BuildingCost(_placeType)))
            : _buildMode ? Textes.T("mode_murs", _data.Forts.Count > 0 ? _data.Forts[_fortType].Name : "", _data.Forts.Count > 0 ? Textes.Cout(_data.Forts[_fortType].Cost) : "",
                                    _sim.IsFortUnlocked(_fortType) ? "" : Textes.T("verrouille"))
            : Textes.T("mode_commandement");

        _hud.Info.Text =
            Textes.T("hud_ressources", res[0], res[1], res[2], res[3], _sim.PopulationUsed, _sim.PopulationCap) + "\n" +
            Textes.T("hud_age", ageName, ageProgress) + "\n" +
            Textes.T("hud_vague", _sim.Wave, secondsToWave, _sim.WaveScalePercent) + "\n" +
            Textes.T("hud_derniere_vague", lastWave) + "\n" +
            Textes.T("hud_centre", _sim.CoreHp, _sim.CoreMaxHp) + "\n" +
            Textes.T("hud_effectifs", _sim.PlayerUnitCount, _sim.HordeCount, _sim.PendingSpawnCount) + "\n" +
            Textes.T("hud_recherche", _sim.Kills, _sim.ResearchPoints) + (research.Length > 0 ? "\n" + research : "") + "\n" +
            Textes.T("hud_perf", _tickMs.ToString("0.0"), Engine.GetFramesPerSecond()) + "\n" +
            Textes.T("hud_tick", _sim.Tick, _sim.StateHash.ToString("X16")) + "\n" +
            (_camera.Strategic ? Textes.T("vue_strategique") + "\n" : "") +
            Textes.T("hud_mode", mode, _selected.Count) + "\n" +
            Textes.T("hud_controle", Textes.T("formation_" + _formation), Textes.T("posture_" + _stanceCycle), Textes.T(_sim.GatesOpen ? "portes_ouvertes" : "portes_fermees"));

        _hud.Help.Text = Textes.T("aide", Simulation.WallWoodCost);
        _hud.Panel.Text = _researchOpen ? ResearchPanelText() : BuildingPanelText();
        _hud.Event.Text = _sim.Tick - _sim.LastEventTick < 4 * Simulation.TicksPerSecond ? Textes.T(_sim.LastEventKey, _sim.LastEventArg) : "";
        _hud.Banner.Text = _sim.GameOver ? Textes.T("fin_partie", _sim.Wave, _sim.Kills) : "";
    }

    private string BuildingPanelText()
    {
        if (_selectedBuilding < 0 || _selectedBuilding >= _sim.Buildings.Count) return "";
        Building b = _sim.Buildings[_selectedBuilding];
        if (!b.Alive) { _selectedBuilding = -1; return ""; }
        BuildingType bt = _data.Buildings[b.Type];
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(Textes.T("panneau_batiment", bt.Name, b.Level, b.Hp, b.MaxHp, bt.ProductionSlots[b.Level - 1]));
        if (!b.Built)
        {
            sb.AppendLine(Textes.T("panneau_chantier", b.BuildRemainingTicks / Simulation.TicksPerSecond, b.Builders));
            return sb.ToString();
        }
        if (b.Queue.Count == 0) sb.AppendLine(Textes.T("panneau_file_vide"));
        else
        {
            var names = new List<string>();
            foreach (int k in b.Queue) names.Add(UnitDefs.All[k].Name);
            sb.AppendLine(Textes.T("panneau_file", string.Join(", ", names)));
        }
        for (int s = 0; s < bt.Produces.Length && s < 9; s++)
        {
            UnitDef def = UnitDefs.All[bt.Produces[s]];
            if (_sim.IsUnitUnlocked(bt.Produces[s]))
                sb.AppendLine(Textes.T("panneau_unite", s + 1, def.Name, Textes.Cout(def.Cost)));
            else
            {
                string why = _sim.Age < def.Age ? Textes.T("age_requis", def.Age) : Textes.T("techno_requise", def.TechIndex >= 0 ? _data.Techs[def.TechIndex].Name : "");
                sb.AppendLine(Textes.T("panneau_unite_verrouillee", def.Name, why));
            }
        }
        return sb.ToString();
    }

    private string ResearchPanelText()
    {
        RefreshResearchList();
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(Textes.T("panneau_recherches", _researchPage + 1));
        if (_researchList.Count == 0) sb.AppendLine(Textes.T("panneau_aucune_tech"));
        for (int s = 0; s < 9; s++)
        {
            int k = _researchPage * 9 + s;
            if (k >= _researchList.Count) break;
            TechDef t = _data.Techs[_researchList[k]];
            sb.AppendLine(Textes.T("panneau_tech", s + 1, t.Age, t.Name, _sim.TechCost(t.Index), t.DurationTicks / Simulation.TicksPerSecond, t.Effect));
        }
        return sb.ToString();
    }
}
