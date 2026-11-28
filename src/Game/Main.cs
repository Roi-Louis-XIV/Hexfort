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

    public override void _Ready()
    {
        StartNewGame();
    }

    private void StartNewGame()
    {
        foreach (Node child in GetChildren()) child.QueueFree();
        _selected.Clear();
        _selectedGen.Clear();
        for (int g = 0; g < 10; g++) { _groups[g] = null; _groupsGen[g] = null; }
        _buildMode = false;
        _dragging = false;
        _accumulator = 0;

        _sim = new Simulation(Seed);

        _world = new WorldRenderer();
        AddChild(_world);
        _world.Build(_sim);

        _units = new UnitRenderer();
        AddChild(_units);

        _camera = new RtsCamera();
        _camera.SetPivot(new Vector3(_sim.CoreCenterXMm / 1000f, 0f, _sim.CoreCenterYMm / 1000f + 10f));
        AddChild(_camera);

        _hud = new Hud();
        AddChild(_hud);
    }

    public override void _Process(double delta)
    {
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
        _units.Render(_sim, alpha, _selected, _selectedGen, _now);
        UpdateHud();
    }

    // ------------------------------------------------------------------ Entrées

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mouseButton) HandleMouseButton(mouseButton);
        else if (@event is InputEventMouseMotion motion) HandleMouseMotion(motion);
        else if (@event is InputEventKey key && key.Pressed && !key.Echo) HandleKey(key);
    }

    private void HandleMouseButton(InputEventMouseButton e)
    {
        if (e.ButtonIndex == MouseButton.WheelUp && e.Pressed) { _camera.Zoom(0.88f); return; }
        if (e.ButtonIndex == MouseButton.WheelDown && e.Pressed) { _camera.Zoom(1.14f); return; }

        if (e.ButtonIndex == MouseButton.Left)
        {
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
            IssueMoveOrder(e.Position);
        }
    }

    private void HandleMouseMotion(InputEventMouseMotion e)
    {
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

        switch (physical)
        {
            case Key.B:
                _buildMode = !_buildMode;
                CancelBuildDrag();
                _hud.Selection.Active = false;
                break;
            case Key.Escape:
                if (_buildMode) { _buildMode = false; CancelBuildDrag(); }
                else { _selected.Clear(); _selectedGen.Clear(); }
                break;
            case Key.H:
                _sim.Enqueue(new SpawnUnitsCommand { Kind = UnitKind.ManAtArms, Count = e.ShiftPressed ? 50 : 10 });
                break;
            case Key.J:
                _sim.Enqueue(new SpawnUnitsCommand { Kind = UnitKind.Archer, Count = e.ShiftPressed ? 50 : 10 });
                break;
            case Key.K:
                _sim.Enqueue(new SpawnUnitsCommand { Kind = UnitKind.Peasant, Count = e.ShiftPressed ? 25 : 5 });
                break;
            case Key.F8:
                _sim.Enqueue(new AddResourcesCommand { Amount = 1000 });
                break;
            case Key.Tab:
                SelectAllOfKind(UnitKind.Peasant, idleOnly: true);
                break;
            case Key.N:
                _sim.Enqueue(new NextWaveCommand());
                break;
            case Key.Pageup:
                _sim.Enqueue(new SetWaveScaleCommand { Percent = _sim.WaveScalePercent * 2 });
                break;
            case Key.Pagedown:
                _sim.Enqueue(new SetWaveScaleCommand { Percent = _sim.WaveScalePercent / 2 });
                break;
            case Key.F9:
                _sim.Enqueue(new BenchmarkCommand { EnemyCount = 20000 });
                break;
            case Key.R:
                if (e.CtrlPressed || _sim.GameOver) StartNewGame();
                break;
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
    }

    /// <summary>
    /// Clic droit : sur une ressource, les paysans sélectionnés vont la récolter (les soldats s'y rendent) ;
    /// ailleurs, toute la sélection se déplace.
    /// </summary>
    private void IssueMoveOrder(Vector2 screenPos)
    {
        if (_selected.Count == 0) return;
        if (!_camera.ScreenToGround(screenPos, out Vector3 hit)) return;
        int cell = CellUnderMouse(screenPos);

        var movers = new List<int>();
        var moversGen = new List<int>();
        var harvesters = new List<int>();
        var harvestersGen = new List<int>();
        bool onResource = cell >= 0 && _sim.Grid.IsResource(cell);
        for (int k = 0; k < _selected.Count; k++)
        {
            int i = _selected[k];
            if (!_sim.IsValidPlayerUnit(i, _selectedGen[k])) continue;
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

    private void CommitWalls()
    {
        if (_buildCells.Count > 0) _sim.Enqueue(new BuildWallsCommand { Cells = _buildCells.ToArray() });
        CancelBuildDrag();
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
        string lastWave = _sim.Wave > 0 ? $"{_sim.LastWaveSize} ennemis par le {_sim.LastWaveSides}" : "aucune";
        long[] res = _sim.Resources;
        _hud.Info.Text =
            $"Nourriture {res[0]}   Bois {res[1]}   Pierre {res[2]}   Or {res[3]}\n" +
            $"Vague {_sim.Wave}  —  prochaine dans {secondsToWave} s   (taille des vagues : {_sim.WaveScalePercent} %)\n" +
            $"Dernière vague : {lastWave}\n" +
            $"Centre-ville : {_sim.CoreHp} / {_sim.CoreMaxHp} PV\n" +
            $"Soldats : {_sim.PlayerUnitCount}   Ennemis : {_sim.HordeCount}   En approche : {_sim.PendingSpawnCount}\n" +
            $"Ennemis tués : {_sim.Kills}   Points de recherche : {_sim.ResearchPoints}\n" +
            $"Simulation : {_tickMs:0.0} ms par tick (budget 50 ms)   Affichage : {Engine.GetFramesPerSecond()} FPS\n" +
            $"Tick {_sim.Tick}   Empreinte {_sim.StateHash:X16}\n" +
            $"Mode : {(_buildMode ? "CONSTRUCTION (glisser pour tracer un mur, Échap pour sortir)" : "commandement")}   Sélection : {_selected.Count}";

        _hud.Help.Text =
            "Caméra : ZQSD / WASD ou flèches · molette = zoom · A/E (Q/E en QWERTY) = rotation\n" +
            "Clic gauche + glisser = sélectionner · clic droit = déplacer · Ctrl+1..9 = créer un groupe · 1..9 = rappeler\n" +
            "Clic droit sur un arbre, des baies, de la pierre ou de l'or avec des paysans = récolter · Tab = paysans inactifs\n" +
            $"B = murs ({Simulation.WallWoodCost} bois/case) · H = homme d'armes (50 nourr., 20 or) · J = archer (30 nourr., 40 bois) · K = paysan (50 nourr.) · Maj = ×5\n" +
            "N = vague suivante · Pg.Préc / Pg.Suiv = vagues ×2 / ÷2 · F8 = +1000 ressources · F9 = test 20 000 ennemis · Ctrl+R = recommencer";

        _hud.Banner.Text = _sim.GameOver
            ? $"Le centre-ville est tombé à la vague {_sim.Wave}.\n{_sim.Kills} ennemis tués. Appuie sur R pour recommencer."
            : "";
    }
}
