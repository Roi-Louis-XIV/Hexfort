using System.Collections.Generic;

namespace Hexfort.Sim;

/// <summary>Un tir à distance, pour l'affichage des flèches.</summary>
public struct Shot
{
    public int FromX, FromY, ToX, ToY;
}

/// <summary>
/// Simulation complète du jeu, 100 % déterministe :
/// - uniquement des entiers (positions en mm), jamais de float ;
/// - un seul générateur aléatoire (DetRng), initialisé avec la graine de la partie ;
/// - les unités sont toujours parcourues dans l'ordre de leur index ;
/// - les joueurs n'agissent que par des Command, appliquées au début d'un tick.
/// Aucune dépendance à Godot : ce code peut être testé seul et tourner à l'identique sur chaque PC (lockstep).
/// </summary>
public sealed partial class Simulation
{
    public const int TicksPerSecond = 20;
    public const int MaxUnits = 120000;
    /// <summary>Carte carrée : côté en cases (1 case = 1 m), choisi à la création de la partie.</summary>
    public readonly int MapSize;
    public readonly int MapMm;
    public const int BucketMm = 4000;

    private const int MaxOrders = 32;
    private const int FirstWaveDelayTicks = 60 * TicksPerSecond;
    private const int WaveIntervalTicks = 45 * TicksPerSecond;
    private const int WaveSpawnSpreadTicks = 6 * TicksPerSecond;
    private const int CoreHalfCells = 3;
    private const int WallRingHalfCells = 20;
    private const int AggroRangeMm = 8000;
    private const int HeightRangeBonusMm = 2000;

    // Économie.
    public const int WallWoodCost = 20;
    private const int GatherTicks = 10;          // un paysan récolte 1 ressource toutes les 0,5 s
    private const int CarryCapacity = 10;
    private const int HarvestSearchRadius = 14;  // cases, pour retrouver une ressource du même type
    private const int MaxResourceFields = 64;
    private static readonly int[] ResourceAmountByType = { 0, 0, 0, 0, 150, 100, 400, 400 };

    /// <summary>États de travail d'un paysan.</summary>
    private const byte WorkIdle = 0, WorkToResource = 1, WorkGathering = 2, WorkToCore = 3, WorkConstruct = 4, WorkFortSite = 5, WorkFarm = 6;

    private static readonly string[] SideNames = { "nord", "sud", "ouest", "est" };

    public readonly Grid Grid;
    private readonly DetRng _rng;

    // Unités, stockées en tableaux parallèles (rapide pour des dizaines de milliers d'unités).
    public readonly int[] X = new int[MaxUnits];
    public readonly int[] Y = new int[MaxUnits];
    public readonly int[] PrevX = new int[MaxUnits];
    public readonly int[] PrevY = new int[MaxUnits];
    public readonly int[] Hp = new int[MaxUnits];
    public readonly int[] Cooldown = new int[MaxUnits];
    public readonly int[] Order = new int[MaxUnits];
    public readonly int[] Generation = new int[MaxUnits];
    private readonly int[] _target = new int[MaxUnits];
    private readonly int[] _targetGen = new int[MaxUnits];
    private readonly int[] _chase = new int[MaxUnits];
    private readonly int[] _chaseGen = new int[MaxUnits];
    public readonly int[] Carry = new int[MaxUnits];
    public readonly byte[] CarryKind = new byte[MaxUnits];
    public readonly byte[] WorkState = new byte[MaxUnits];
    private readonly int[] _harvestCell = new int[MaxUnits];
    private readonly byte[] _harvestKind = new byte[MaxUnits];
    private readonly int[] _buildTarget = new int[MaxUnits]; // chantier du paysan (index de bâtiment) ou -1
    private readonly int[] _fleeTicks = new int[MaxUnits];   // > 0 : le paysan fuit vers le centre-ville
    public bool IsFleeing(int i) => _fleeTicks[i] > 0;
    public readonly byte[] Kind = new byte[MaxUnits];
    public readonly bool[] Alive = new bool[MaxUnits];
    public int HighWater;
    private readonly Stack<int> _free = new Stack<int>();

    public int PlayerUnitCount;
    public int HordeCount;

    // État de la partie.
    public int Tick;
    public int Wave;
    public int NextWaveTick;
    public int WaveScalePercent = 100;
    public long Kills;
    public long ResearchPoints;
    public int CoreHp;
    public int CoreMaxHp = 20000;
    public bool GameOver;
    public int CoreCenterXMm;
    public int CoreCenterYMm;
    public int LastWaveSize;
    public string LastWaveSides = "";
    public long StateHash;

    /// <summary>Stock de ressources du joueur : nourriture, bois, pierre, or.</summary>
    public readonly long[] Resources = { 400, 300, 200, 200 };

    public readonly List<Shot> Shots = new List<Shot>();

    private readonly Queue<Command> _commands = new Queue<Command>();

    private struct PendingSpawn
    {
        public int Tick;
        public UnitKind Kind;
        public int X, Y;
    }
    private readonly List<PendingSpawn> _pending = new List<PendingSpawn>();
    public int PendingSpawnCount => _pending.Count;

    // Champ de flux de la horde, vers le centre-ville.
    private readonly FlowField _hordeField;
    private readonly List<int> _coreCells = new List<int>();
    private int _hordeFieldVersion = -1;
    private int _hordeFieldTick = -1000;

    // Ordres de déplacement du joueur : un champ de flux par ordre.
    private sealed class OrderInfo
    {
        public int Id;
        public FlowField Field;
        public int ArrivalCost;
        public bool AttackMove; // attaque en mouvement (charge) : on combat tout ce qu'on croise
    }
    private readonly List<OrderInfo> _orders = new List<OrderInfo>();
    private readonly Dictionary<int, OrderInfo> _ordersById = new Dictionary<int, OrderInfo>();
    private readonly Stack<FlowField> _fieldPool = new Stack<FlowField>();
    private int _nextOrderId = 1;

    // Grille spatiale : chaque unité ne regarde que les cases autour d'elle.
    private readonly int _bucketsW;
    private readonly int _bucketsH;
    private readonly int[] _bucketStart;
    private readonly int[] _bucketFill;
    private readonly int[] _bucketItems = new int[MaxUnits];
    private readonly int[] _bucketOf = new int[MaxUnits];

    private int _lastFirstSide = -1;

    // Champ de flux des paysans vers le centre-ville, et un champ par case de ressource exploitée.
    private readonly FlowField _coreField;
    private readonly List<int> _coreApproachCells = new List<int>();
    private int _coreFieldVersion = -1;
    private int _coreFieldTick = -1000;
    private readonly Dictionary<int, FlowField> _resourceFields = new Dictionary<int, FlowField>();
    private readonly Queue<int> _resourceFieldOrder = new Queue<int>();

    /// <param name="data">Données du jeu (data/*.json). Sans données, le prototype utilise sa petite table intégrée.</param>
    /// <param name="mapSizeCells">Côté de la carte en cases (0 : taille par défaut des données, sinon 256).</param>
    public Simulation(ulong seed, GameData data = null, int mapSizeCells = 0)
    {
        if (mapSizeCells <= 0) mapSizeCells = data != null ? data.DefaultMapSize : 256;
        MapSize = (SimMath.Clamp(mapSizeCells, 128, 1024) + 3) / 4 * 4; // multiple de 4 (grille spatiale de 4 m)
        MapMm = MapSize * Grid.CellMm;
        if (data != null) UnitDefs.Use(data);
        Data = data;
        _rng = new DetRng(seed);
        Grid = new Grid(MapSize, MapSize);
        _bucketsW = MapMm / BucketMm;
        _bucketsH = MapMm / BucketMm;
        _bucketStart = new int[_bucketsW * _bucketsH + 1];
        _bucketFill = new int[_bucketsW * _bucketsH];

        GenerateMap();
        _hordeField = new FlowField(Grid, true);
        UpdateHordeField(force: true);
        _coreField = new FlowField(Grid, false);
        UpdateCoreField(force: true);

        CoreHp = CoreMaxHp;
        NextWaveTick = FirstWaveDelayTicks;
        InitKingdom(data);

        if (data != null)
        {
            for (int r = 0; r < 4; r++) Resources[r] = data.StartResources[r];
            foreach ((int kind, int count) in data.StartUnits) SpawnNearCore((UnitKind)kind, count);
        }
        else
        {
            SpawnNearCore(UnitKind.ManAtArms, 100);
            SpawnNearCore(UnitKind.Archer, 100);
            SpawnNearCore(UnitKind.Peasant, 20);
        }
    }

    // ------------------------------------------------------------------ API

    public void Enqueue(Command command) => _commands.Enqueue(command);

    public void Step()
    {
        if (GameOver)
        {
            Shots.Clear();
            for (int i = 0; i < HighWater; i++) { PrevX[i] = X[i]; PrevY[i] = Y[i]; }
            return;
        }

        ApplyCommands();

        for (int i = 0; i < HighWater; i++)
        {
            if (!Alive[i]) continue;
            PrevX[i] = X[i];
            PrevY[i] = Y[i];
        }
        Shots.Clear();

        if (Tick >= NextWaveTick) StartWave();
        ProcessPendingSpawns();
        UpdateKingdom();
        UpdateHordeField(force: false);
        UpdateCoreField(force: false);
        BuildBuckets();
        BuildAuraList();

        for (int i = 0; i < HighWater; i++)
        {
            if (Alive[i] && Hp[i] > 0) UpdateUnit(i);
        }

        RemoveDead();
        Tick++;
        if (Tick % 10 == 0) ComputeHash();
    }

    public int TicksUntilNextWave => NextWaveTick - Tick;

    // ------------------------------------------------------------------ Carte

    private void GenerateMap()
    {
        int c = MapSize / 2;
        // Plus la carte est grande, plus il y a de rochers, de forêts et de gisements (proportionnel à la surface).
        int areaScale = SimMath.Clamp(MapSize * MapSize / (256 * 256), 1, 16);
        CoreCenterXMm = c * Grid.CellMm;
        CoreCenterYMm = c * Grid.CellMm;

        for (int y = c - CoreHalfCells; y < c + CoreHalfCells; y++)
        for (int x = c - CoreHalfCells; x < c + CoreHalfCells; x++)
        {
            int idx = Grid.Index(x, y);
            Grid.Cells[idx] = CellType.Core;
            _coreCells.Add(idx);
        }

        // Rochers infranchissables, loin de la base.
        for (int k = 0; k < 70 * areaScale; k++)
        {
            int rx = _rng.Range(4, MapSize - 4);
            int ry = _rng.Range(4, MapSize - 4);
            if (SimMath.Abs(rx - c) < 34 && SimMath.Abs(ry - c) < 34) continue;
            int r = _rng.Range(1, 5);
            for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                if (dx * dx + dy * dy > r * r + _rng.Range(0, 3)) continue;
                int x = rx + dx, y = ry + dy;
                if (!Grid.InBounds(x, y)) continue;
                int idx = Grid.Index(x, y);
                if (Grid.Cells[idx] == CellType.Empty) Grid.Cells[idx] = CellType.Rock;
            }
        }

        // Ressources : bosquets et baies dans l'enceinte, forêts, carrières et filons d'or au-dehors.
        PlaceCluster(c - 12, c - 12, 2, CellType.Tree);
        PlaceCluster(c + 11, c + 12, 2, CellType.Tree);
        PlaceCluster(c + 12, c - 11, 1, CellType.Berries);
        PlaceCluster(c - 11, c + 11, 1, CellType.Berries);
        for (int k = 0; k < 45 * areaScale; k++)
        {
            int fx = _rng.Range(6, MapSize - 6), fy = _rng.Range(6, MapSize - 6);
            if (SimMath.Abs(fx - c) < 26 && SimMath.Abs(fy - c) < 26) continue;
            PlaceCluster(fx, fy, _rng.Range(3, 8), CellType.Tree);
        }
        for (int k = 0; k < 10 * areaScale; k++) PlaceClusterAround(c, 26, 70 * MapSize / 256, _rng.Range(1, 3), CellType.Berries);
        for (int k = 0; k < 8 * areaScale; k++) PlaceClusterAround(c, 26, 80 * MapSize / 256, _rng.Range(1, 3), CellType.Stone);
        for (int k = 0; k < 5 * areaScale; k++) PlaceClusterAround(c, 30, 90 * MapSize / 256, 1, CellType.Gold);

        // Enceinte de départ : un carré de murs autour du centre-ville.
        for (int i = -WallRingHalfCells; i < WallRingHalfCells; i++)
        {
            Grid.TryPlaceWall(Grid.Index(c + i, c - WallRingHalfCells));
            Grid.TryPlaceWall(Grid.Index(c + i, c + WallRingHalfCells - 1));
            Grid.TryPlaceWall(Grid.Index(c - WallRingHalfCells, c + i));
            Grid.TryPlaceWall(Grid.Index(c + WallRingHalfCells - 1, c + i));
        }
        GenerateTerrain();
    }

    private void PlaceCluster(int cx, int cy, int radius, CellType type)
    {
        for (int dy = -radius; dy <= radius; dy++)
        for (int dx = -radius; dx <= radius; dx++)
        {
            if (dx * dx + dy * dy > radius * radius + _rng.Range(0, 3)) continue;
            int x = cx + dx, y = cy + dy;
            if (!Grid.InBounds(x, y)) continue;
            if (type == CellType.Tree && _rng.Range(0, 100) < 25) continue; // forêts clairsemées
            Grid.PlaceResource(Grid.Index(x, y), type, ResourceAmountByType[(int)type]);
        }
    }

    /// <summary>Place un amas à une distance aléatoire du centre, comprise entre minDist et maxDist cases.</summary>
    private void PlaceClusterAround(int c, int minDist, int maxDist, int radius, CellType type)
    {
        for (int tries = 0; tries < 20; tries++)
        {
            int x = c + _rng.Range(-maxDist, maxDist);
            int y = c + _rng.Range(-maxDist, maxDist);
            if (SimMath.Abs(x - c) < minDist && SimMath.Abs(y - c) < minDist) continue;
            if (!Grid.InBounds(x, y)) continue;
            PlaceCluster(x, y, radius, type);
            return;
        }
    }

    // ------------------------------------------------------------------ Commandes

    private void ApplyCommands()
    {
        while (_commands.Count > 0)
        {
            Command cmd = _commands.Dequeue();
            switch (cmd)
            {
                case MoveCommand move: ApplyMove(move); break;
                case BuildWallsCommand build:
                    foreach (int cell in build.Cells)
                    {
                        if (Resources[(int)ResourceKind.Wood] < WallWoodCost) break;
                        if (Grid.TryPlaceWall(cell)) Resources[(int)ResourceKind.Wood] -= WallWoodCost;
                    }
                    break;
                case SpawnUnitsCommand spawn: BuyUnits(spawn.Kind, spawn.Count); break;
                case HarvestCommand harvest: ApplyHarvest(harvest); break;
                case AddResourcesCommand add:
                    for (int r = 0; r < Resources.Length; r++) Resources[r] += add.Amount;
                    ResearchPoints += add.ResearchPoints;
                    break;
                case NextWaveCommand _: NextWaveTick = Tick; break;
                case SetWaveScaleCommand scale: WaveScalePercent = SimMath.Clamp(scale.Percent, 10, 100000); break;
                case BenchmarkCommand bench: QueueBenchmark(bench.EnemyCount); break;
                case PlaceBuildingCommand place: ApplyPlaceBuilding(place); break;
                case TrainUnitsCommand train: ApplyTrainUnits(train); break;
                case StartResearchCommand research: ApplyStartResearch(research); break;
                case AdvanceAgeCommand _: ApplyAdvanceAge(); break;
                case ConstructCommand construct: ApplyConstruct(construct); break;
                case BuildFortCommand fort: ApplyBuildFort(fort); break;
                case UpgradeWallsCommand upgrade: ApplyUpgradeWalls(upgrade); break;
                case ToggleGatesCommand gates: ApplyToggleGates(gates); break;
                case ConstructSitesCommand sites: ApplyConstructSites(sites); break;
                case SetStanceCommand stance: ApplyStance(stance); break;
                case GarrisonCommand garrison: ApplyGarrison(garrison); break;
                case SetRallyCommand rally: ApplyRally(rally); break;
            }
        }
    }

    private void ApplyMove(MoveCommand move)
    {
        int valid = 0;
        for (int k = 0; k < move.Units.Length; k++)
        {
            int i = move.Units[k];
            if (IsValidPlayerUnit(i, move.Generations[k])) valid++;
        }
        if (valid == 0) return;

        int target = Grid.CellIndexAtMm(SimMath.Clamp(move.TargetXMm, 0, MapMm - 1), SimMath.Clamp(move.TargetYMm, 0, MapMm - 1));
        target = NearestNonRock(target);

        var order = new OrderInfo
        {
            Id = _nextOrderId++,
            Field = _fieldPool.Count > 0 ? _fieldPool.Pop() : new FlowField(Grid, false),
            ArrivalCost = 10 + (int)SimMath.ISqrt(valid) * 6,
            AttackMove = move.AttackMove,
        };
        order.Field.Build(new List<int> { target });
        _orders.Add(order);
        _ordersById[order.Id] = order;

        if (_orders.Count > MaxOrders)
        {
            OrderInfo old = _orders[0];
            _orders.RemoveAt(0);
            _ordersById.Remove(old.Id);
            _fieldPool.Push(old.Field);
            for (int i = 0; i < HighWater; i++) if (Order[i] == old.Id) Order[i] = 0;
        }

        for (int k = 0; k < move.Units.Length; k++)
        {
            int i = move.Units[k];
            if (IsValidPlayerUnit(i, move.Generations[k]))
            {
                Order[i] = order.Id;
                WorkState[i] = WorkIdle; // un ordre de déplacement interrompt la récolte
                _farm[i] = -1;
                _hasSlot[i] = false;
                Unpost(i);
            }
        }
        if (move.Formation > 0 && valid > 1) AssignFormation(move, valid);
    }

    /// <summary>Achète autant d'unités que possible (jusqu'à count) avec le stock actuel.</summary>
    private void BuyUnits(UnitKind kind, int count)
    {
        int[] cost = UnitDefs.Get(kind).Cost;
        for (int n = 0; n < count; n++)
        {
            bool affordable = true;
            for (int r = 0; r < 4; r++) if (Resources[r] < cost[r]) affordable = false;
            if (!affordable) return;
            for (int r = 0; r < 4; r++) Resources[r] -= cost[r];
            SpawnNearCore(kind, 1);
        }
    }

    private void ApplyHarvest(HarvestCommand harvest)
    {
        if (harvest.Cell >= 0 && Grid.Cells[harvest.Cell] == CellType.Building) { ApplyFarm(harvest); return; }
        if (!Grid.IsResource(harvest.Cell)) return;
        byte kind = (byte)Grid.ResourceKindOf(Grid.Cells[harvest.Cell]);
        for (int k = 0; k < harvest.Units.Length; k++)
        {
            int i = harvest.Units[k];
            if (!IsValidPlayerUnit(i, harvest.Generations[k]) || Kind[i] != (byte)UnitKind.Peasant) continue;
            _harvestCell[i] = harvest.Cell;
            _harvestKind[i] = kind;
            WorkState[i] = WorkToResource;
            Order[i] = 0;
        }
    }

    public bool IsValidPlayerUnit(int i, int generation)
    {
        return i >= 0 && i < HighWater && Alive[i] && Generation[i] == generation
               && UnitDefs.All[Kind[i]].Team == Teams.Player;
    }

    private int NearestNonRock(int index)
    {
        if (!Grid.IsSolid(Grid.Cells[index]) && Grid.Cells[index] != CellType.Building) return index;
        int cx = Grid.CellX(index), cy = Grid.CellY(index);
        for (int r = 1; r < 10; r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            int x = cx + dx, y = cy + dy;
            if (!Grid.InBounds(x, y)) continue;
            int idx = Grid.Index(x, y);
            if (!Grid.IsSolid(Grid.Cells[idx]) && Grid.Cells[idx] != CellType.Building) return idx;
        }
        return index;
    }

    // ------------------------------------------------------------------ Apparitions et vagues

    private int SpawnUnit(UnitKind kind, int x, int y)
    {
        int i;
        if (_free.Count > 0) i = _free.Pop();
        else if (HighWater < MaxUnits) i = HighWater++;
        else return -1;

        UnitDef def = UnitDefs.Get(kind);
        X[i] = x; Y[i] = y; PrevX[i] = x; PrevY[i] = y;
        ResetCombatState(i);
        ResetEconomyState(i);
        // PV : bonus de recherche pour le joueur, bonus de vague pour la horde.
        int maxHp = def.MaxHp;
        if (def.Team == Teams.Player) { if (ModHp.Length > (int)kind) maxHp = maxHp * (100 + ModHp[(int)kind]) / 100; _bonusPct[i] = 0; }
        else { _bonusPct[i] = Data != null ? System.Math.Max(0, Wave - 1) * Data.WaveGrowthPercent : 0; maxHp = maxHp * (100 + _bonusPct[i]) / 100; }
        _maxHp[i] = maxHp;
        Hp[i] = maxHp;
        Cooldown[i] = 0;
        Order[i] = 0;
        Carry[i] = 0;
        WorkState[i] = WorkIdle;
        _harvestCell[i] = -1;
        _buildTarget[i] = -1;
        _fleeTicks[i] = 0;
        _target[i] = -1;
        _chase[i] = -1;
        Generation[i]++;
        Kind[i] = (byte)kind;
        Alive[i] = true;
        if (def.Team == Teams.Player) { PlayerUnitCount++; PopulationUsed += def.Population; } else HordeCount++;
        return i;
    }

    private void SpawnNearCore(UnitKind kind, int count)
    {
        int range = (WallRingHalfCells - 3) * Grid.CellMm;
        for (int n = 0; n < count; n++)
        {
            for (int tries = 0; tries < 20; tries++)
            {
                int x = CoreCenterXMm + _rng.Range(-range, range);
                int y = CoreCenterYMm + _rng.Range(-range, range);
                if (Grid.Cells[Grid.CellIndexAtMm(x, y)] != CellType.Empty) continue;
                SpawnUnit(kind, x, y);
                break;
            }
        }
    }


    private void QueueBenchmark(int count)
    {
        for (int k = 0; k < count; k++)
        {
            int r = _rng.Range(0, 1000);
            UnitKind kind = r < 20 ? UnitKind.Troll : (r < 150 ? UnitKind.Orc : UnitKind.Goblin);
            int side = k % 4;
            EdgePosition(side, MapMm / 2, MapMm / 2 - 4 * Grid.CellMm, out int x, out int y);
            _pending.Add(new PendingSpawn { Tick = Tick + k * 2 * TicksPerSecond / count, Kind = kind, X = x, Y = y });
        }
    }

    private void EdgePosition(int side, int anchor, int spread, out int x, out int y)
    {
        int along = SimMath.Clamp(anchor + _rng.Range(-spread, spread), 2 * Grid.CellMm, MapMm - 2 * Grid.CellMm);
        int depth = _rng.Range(300, 4000);
        switch (side)
        {
            case 0: x = along; y = depth; break;
            case 1: x = along; y = MapMm - 1 - depth; break;
            case 2: x = depth; y = along; break;
            default: x = MapMm - 1 - depth; y = along; break;
        }
    }

    private void ProcessPendingSpawns()
    {
        int write = 0;
        for (int k = 0; k < _pending.Count; k++)
        {
            PendingSpawn p = _pending[k];
            if (p.Tick <= Tick)
            {
                if (Grid.Cells[Grid.CellIndexAtMm(p.X, p.Y)] == CellType.Empty) SpawnUnit(p.Kind, p.X, p.Y);
            }
            else
            {
                _pending[write++] = p;
            }
        }
        _pending.RemoveRange(write, _pending.Count - write);
    }

    // ------------------------------------------------------------------ Mise à jour des unités

    private void UpdateHordeField(bool force)
    {
        if (Grid.Version == _hordeFieldVersion) return;
        if (!force && Tick - _hordeFieldTick < 10) return; // au plus 2 recalculs par seconde
        _hordeField.Build(_coreCells);
        _hordeFieldVersion = Grid.Version;
        _hordeFieldTick = Tick;
    }

    private void BuildBuckets()
    {
        int nb = _bucketsW * _bucketsH;
        System.Array.Clear(_bucketStart, 0, _bucketStart.Length);
        for (int i = 0; i < HighWater; i++)
        {
            if (!Alive[i]) continue;
            int b = BucketIndex(X[i], Y[i]);
            _bucketOf[i] = b;
            _bucketStart[b + 1]++;
        }
        for (int b = 1; b <= nb; b++) _bucketStart[b] += _bucketStart[b - 1];
        System.Array.Copy(_bucketStart, _bucketFill, nb);
        for (int i = 0; i < HighWater; i++)
        {
            if (!Alive[i]) continue;
            _bucketItems[_bucketFill[_bucketOf[i]]++] = i;
        }
    }

    private int BucketIndex(int x, int y)
    {
        int bx = SimMath.Clamp(x / BucketMm, 0, _bucketsW - 1);
        int by = SimMath.Clamp(y / BucketMm, 0, _bucketsH - 1);
        return by * _bucketsW + bx;
    }

    private int FindTarget(int i, int team, int rangeMm)
    {
        UnitDef def = UnitDefs.All[Kind[i]];
        int search = rangeMm + def.RadiusMm + 1100;
        int bx0 = SimMath.Clamp((X[i] - search) / BucketMm, 0, _bucketsW - 1);
        int bx1 = SimMath.Clamp((X[i] + search) / BucketMm, 0, _bucketsW - 1);
        int by0 = SimMath.Clamp((Y[i] - search) / BucketMm, 0, _bucketsH - 1);
        int by1 = SimMath.Clamp((Y[i] + search) / BucketMm, 0, _bucketsH - 1);

        int best = -1;
        long bestD2 = long.MaxValue;
        int scanned = 0;
        for (int by = by0; by <= by1; by++)
        for (int bx = bx0; bx <= bx1; bx++)
        {
            int b = by * _bucketsW + bx;
            for (int s = _bucketStart[b]; s < _bucketStart[b + 1]; s++)
            {
                int j = _bucketItems[s];
                if (Hp[j] <= 0) continue;
                UnitDef dj = UnitDefs.All[Kind[j]];
                if (dj.Team == team) continue;
                long dx = X[j] - X[i];
                long dy = Y[j] - Y[i];
                long d2 = dx * dx + dy * dy;
                long reach = rangeMm + def.RadiusMm + dj.RadiusMm;
                if (d2 <= reach * reach && d2 < bestD2)
                {
                    bestD2 = d2;
                    best = j;
                }
                if (++scanned > 256) return best;
            }
        }
        return best;
    }


    // ------------------------------------------------------------------ Économie

    private void UpdatePeasantWork(int i, UnitDef def, int cell)
    {
        int hc = _harvestCell[i];
        bool resourceLeft = hc >= 0 && Grid.IsResource(hc);

        switch (WorkState[i])
        {
            case WorkToResource:
                if (!resourceLeft && !RetargetHarvest(i)) { WorkState[i] = Carry[i] > 0 ? WorkToCore : WorkIdle; return; }
                hc = _harvestCell[i];
                if (IsNearCell(i, hc, 1600)) { WorkState[i] = WorkGathering; Cooldown[i] = GatherTicksFor((byte)Grid.ResourceKindOf(Grid.Cells[hc])); return; }
                int next = GetResourceField(hc).Next[cell];
                if (next >= 0) MoveToward(i, def, Grid.CenterMmX(next), Grid.CenterMmY(next));
                else MoveToward(i, def, Grid.CenterMmX(hc), Grid.CenterMmY(hc));
                return;

            case WorkGathering:
                if (!resourceLeft)
                {
                    if (Carry[i] > 0) WorkState[i] = WorkToCore;
                    else WorkState[i] = RetargetHarvest(i) ? WorkToResource : WorkIdle;
                    return;
                }
                if (Cooldown[i] > 0) return;
                byte kind = (byte)Grid.ResourceKindOf(Grid.Cells[hc]);
                if (Carry[i] > 0 && CarryKind[i] != kind) Carry[i] = 0;
                CarryKind[i] = kind;
                Carry[i]++;
                Cooldown[i] = GatherTicksFor(kind);
                if (!ResourcesInexhaustible) Grid.Resource[hc]--;
                if (Grid.Resource[hc] <= 0)
                {
                    Grid.DepleteResource(hc);
                    ForgetResourceField(hc);
                }
                if (Carry[i] >= CarryCap()) WorkState[i] = WorkToCore;
                return;

            case WorkToCore:
                ReturnToDepot(i, def, cell, resourceLeft);
                return;
        }
    }

    private bool IsNearCell(int i, int cell, int distanceMm)
    {
        long dx = Grid.CenterMmX(cell) - X[i];
        long dy = Grid.CenterMmY(cell) - Y[i];
        return dx * dx + dy * dy <= (long)distanceMm * distanceMm;
    }

    /// <summary>Cherche, en anneaux autour du paysan, la ressource du même type la plus proche.</summary>
    private bool RetargetHarvest(int i)
    {
        int cell = Grid.CellIndexAtMm(X[i], Y[i]);
        int cx = Grid.CellX(cell), cy = Grid.CellY(cell);
        byte wanted = _harvestKind[i];
        for (int r = 1; r <= HarvestSearchRadius; r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (SimMath.Abs(dx) != r && SimMath.Abs(dy) != r) continue; // seulement le bord de l'anneau
            int x = cx + dx, y = cy + dy;
            if (!Grid.InBounds(x, y)) continue;
            int idx = Grid.Index(x, y);
            if (!Grid.IsResource(idx) || (byte)Grid.ResourceKindOf(Grid.Cells[idx]) != wanted) continue;
            _harvestCell[i] = idx;
            return true;
        }
        _harvestCell[i] = -1;
        return false;
    }

    /// <summary>Champ de flux vers les cases libres qui entourent une ressource (partagé par ses récolteurs).</summary>
    private FlowField GetResourceField(int resourceCell)
    {
        if (_resourceFields.TryGetValue(resourceCell, out FlowField field)) return field;

        var goals = new List<int>();
        int cx = Grid.CellX(resourceCell), cy = Grid.CellY(resourceCell);
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int x = cx + dx, y = cy + dy;
            if ((dx == 0 && dy == 0) || !Grid.InBounds(x, y)) continue;
            int idx = Grid.Index(x, y);
            if (!Grid.IsSolid(Grid.Cells[idx]) && Grid.Cells[idx] != CellType.Core) goals.Add(idx);
        }
        if (goals.Count == 0) goals.Add(resourceCell);

        field = _fieldPool.Count > 0 ? _fieldPool.Pop() : new FlowField(Grid, false);
        field.Build(goals);
        _resourceFields[resourceCell] = field;
        _resourceFieldOrder.Enqueue(resourceCell);
        while (_resourceFieldOrder.Count > MaxResourceFields)
        {
            int old = _resourceFieldOrder.Dequeue();
            ForgetResourceField(old);
        }
        return field;
    }

    private void ForgetResourceField(int resourceCell)
    {
        if (_resourceFields.TryGetValue(resourceCell, out FlowField field))
        {
            _resourceFields.Remove(resourceCell);
            _fieldPool.Push(field);
        }
    }

    private void UpdateCoreField(bool force)
    {
        if (Grid.Version == _coreFieldVersion) return;
        if (!force && Tick - _coreFieldTick < 20) return;
        _coreApproachCells.Clear();
        foreach (int core in _coreCells)
        {
            int cx = Grid.CellX(core), cy = Grid.CellY(core);
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = cx + dx, y = cy + dy;
                if (!Grid.InBounds(x, y)) continue;
                int idx = Grid.Index(x, y);
                if (Grid.Cells[idx] == CellType.Empty && !_coreApproachCells.Contains(idx)) _coreApproachCells.Add(idx);
            }
        }
        _coreField.Build(_coreApproachCells);
        _coreFieldVersion = Grid.Version;
        _coreFieldTick = Tick;
    }

    private bool IsAliveTarget(int j, int generation) => Alive[j] && Hp[j] > 0 && Generation[j] == generation;

    private bool InReach(int i, int j, int rangeMm, UnitDef def)
    {
        long dx = X[j] - X[i];
        long dy = Y[j] - Y[i];
        long reach = rangeMm + def.RadiusMm + UnitDefs.All[Kind[j]].RadiusMm;
        return dx * dx + dy * dy <= reach * reach;
    }






    private void Separate(int i, UnitDef def)
    {
        int b = _bucketOf[i];
        int checks = 0;
        for (int s = _bucketStart[b]; s < _bucketStart[b + 1]; s++)
        {
            int j = _bucketItems[s];
            if (j == i || !Alive[j]) continue;
            if (++checks > 12) break;
            UnitDef dj = UnitDefs.All[Kind[j]];
            int minD = def.RadiusMm + dj.RadiusMm;
            int dx = X[i] - X[j];
            int dy = Y[i] - Y[j];
            if (dx >= minD || dx <= -minD || dy >= minD || dy <= -minD) continue;
            long d2 = (long)dx * dx + (long)dy * dy;
            if (d2 >= (long)minD * minD) continue;
            int d = (int)SimMath.ISqrt(d2);
            if (d == 0) { dx = i < j ? 1 : -1; dy = 0; d = 1; }
            int push = (minD - d) / 2;
            TryMoveTo(i, def, X[i] + dx * push / d, Y[i] + dy * push / d);
        }
    }

    private void RemoveDead()
    {
        for (int i = 0; i < HighWater; i++)
        {
            if (!Alive[i] || Hp[i] > 0) continue;
            Alive[i] = false;
            UnitDef def = UnitDefs.All[Kind[i]];
            if (def.Team == Teams.Horde)
            {
                HordeCount--;
                Kills++;
                ResearchPoints += def.ResearchPoints;
            }
            else
            {
                PlayerUnitCount--;
                PopulationUsed -= def.Population;
            }
            _free.Push(i);
        }
    }

    /// <summary>Empreinte de l'état : en multijoueur, tous les PC doivent obtenir la même valeur au même tick.</summary>
    private void ComputeHash()
    {
        long h = Tick;
        for (int i = 0; i < HighWater; i++)
        {
            if (!Alive[i]) continue;
            h = h * 31 + X[i];
            h = h * 31 + Y[i];
            h = h * 31 + Hp[i];
        }
        h = h * 31 + CoreHp;
        h = KingdomHash(h);
        StateHash = h;
    }
}
