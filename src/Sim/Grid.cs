using System.Collections.Generic;

namespace Hexfort.Sim;

public enum CellType : byte
{
    Empty = 0,
    Rock = 1,
    Wall = 2,
    Core = 3,
    Berries = 4, // nourriture
    Tree = 5,    // bois
    Stone = 6,   // pierre
    Gold = 7,    // or
    Building = 8,   // bâtiment du joueur (voir Grid.BuildingAt)
    Gate = 9,       // porte : ouverte, le joueur passe ; la horde doit la briser
    Ditch = 10,     // fossé : ralentit
    Moat = 11,      // douve : le joueur ne passe pas, la horde nage très lentement
    Bridge = 12,    // pont (sur douve ou rivière)
    Drawbridge = 13,// pont-levis : abaissé = pont, levé = douve
    Stakes = 14,    // pieux : ralentissent et blessent la horde
    Trap = 15,      // piège caché : se déclenche sous la horde
    Water = 16,     // rivière : infranchissable
    Ford = 17,      // gué : rivière peu profonde, lente
    Site = 18,      // chantier de fortification (le type d'origine reste dans SiteUnder)
}

/// <summary>Les quatre ressources du jeu, dans l'ordre des tableaux de ressources.</summary>
public enum ResourceKind : byte
{
    Food = 0,
    Wood = 1,
    Stone = 2,
    Gold = 3,
}

/// <summary>
/// Carte en grille : 1 case = 1 mètre = 1000 mm.
/// </summary>
public sealed class Grid
{
    public const int CellMm = 1000;
    public const int WallMaxHp = 1500;

    public readonly int Width;
    public readonly int Height;
    public readonly CellType[] Cells;
    public readonly int[] StructureHp;
    public readonly int[] Resource; // quantité restante dans une case de ressource
    public readonly int[] BuildingAt; // index du bâtiment qui occupe la case, ou -1
    public readonly int[] StructureMax;  // PV maximum du mur ou de la porte
    public readonly short[] Fort;        // type de fortification (GameData.Forts) de la case, ou -1
    public readonly bool[] Open;         // porte ouverte / pont-levis abaissé
    public readonly int[] SiteWork;      // travail restant sur un chantier (ticks × 100)
    public readonly CellType[] SiteUnder;// type de case sous le chantier (eau pour un pont…)
    public readonly byte[] Height;       // collines et talus : 0 à 3
    public readonly CellType[] Original; // ressource d'origine (pour la repousse)

    /// <summary>Incrémenté à chaque changement de mur (pour le rendu et les champs de flux).</summary>
    public int Version;

    public Grid(int width, int height)
    {
        Width = width;
        Height = height;
        Cells = new CellType[width * height];
        StructureHp = new int[width * height];
        Resource = new int[width * height];
        BuildingAt = new int[width * height];
        StructureMax = new int[width * height];
        Fort = new short[width * height];
        Open = new bool[width * height];
        SiteWork = new int[width * height];
        SiteUnder = new CellType[width * height];
        Height = new byte[width * height];
        Original = new CellType[width * height];
        for (int i = 0; i < Fort.Length; i++) Fort[i] = -1;
        for (int i = 0; i < BuildingAt.Length; i++) BuildingAt[i] = -1;
    }

    public static bool IsResourceType(CellType t) => t >= CellType.Berries && t <= CellType.Gold;
    public bool IsResource(int index) => index >= 0 && IsResourceType(Cells[index]);

    /// <summary>Case infranchissable pour tout le monde (rocher ou ressource).</summary>
    public static bool IsSolid(CellType t) => t == CellType.Rock || t == CellType.Water || IsResourceType(t);

    public static ResourceKind ResourceKindOf(CellType t)
    {
        switch (t)
        {
            case CellType.Berries: return ResourceKind.Food;
            case CellType.Tree: return ResourceKind.Wood;
            case CellType.Stone: return ResourceKind.Stone;
            default: return ResourceKind.Gold;
        }
    }

    public void PlaceResource(int index, CellType type, int amount)
    {
        if (Cells[index] != CellType.Empty) return;
        Cells[index] = type;
        Resource[index] = amount;
    }

    public void DepleteResource(int index)
    {
        if (!IsResource(index)) return;
        Cells[index] = CellType.Empty;
        Resource[index] = 0;
        Version++;
    }

    public int Index(int cx, int cy) => cy * Width + cx;
    public int CellX(int index) => index % Width;
    public int CellY(int index) => index / Width;
    public bool InBounds(int cx, int cy) => cx >= 0 && cy >= 0 && cx < Width && cy < Height;

    public int CellIndexAtMm(int xMm, int yMm)
    {
        int cx = SimMath.Clamp(xMm / CellMm, 0, Width - 1);
        int cy = SimMath.Clamp(yMm / CellMm, 0, Height - 1);
        return Index(cx, cy);
    }

    public int CenterMmX(int index) => CellX(index) * CellMm + CellMm / 2;
    public int CenterMmY(int index) => CellY(index) * CellMm + CellMm / 2;

    public bool TryPlaceWall(int index)
    {
        if (index < 0 || index >= Cells.Length) return false;
        if (Cells[index] != CellType.Empty) return false;
        Cells[index] = CellType.Wall;
        StructureHp[index] = WallMaxHp;
        StructureMax[index] = WallMaxHp;
        Version++;
        return true;
    }

    public void DestroyWall(int index)
    {
        CellType t = Cells[index];
        if (t != CellType.Wall && t != CellType.Gate && t != CellType.Stakes && t != CellType.Bridge && t != CellType.Drawbridge) return;
        // Un pont détruit laisse l'eau ou la douve en dessous.
        Cells[index] = (t == CellType.Bridge || t == CellType.Drawbridge) ? SiteUnder[index] : CellType.Empty;
        StructureHp[index] = 0;
        StructureMax[index] = 0;
        Fort[index] = -1;
        Version++;
    }

    /// <summary>Structure que la horde frappe quand elle lui barre le chemin.</summary>
    public static bool IsHordeObstacle(CellType t) =>
        t == CellType.Wall || t == CellType.Core || t == CellType.Building || t == CellType.Gate;
}

/// <summary>
/// Champ de flux : pour chaque case, la case suivante à prendre pour rejoindre l'objectif.
/// Un seul calcul sert à des milliers d'unités. Calcul de Dijkstra entier et déterministe.
/// </summary>
public sealed class FlowField
{
    public const int Unreachable = int.MaxValue;

    public readonly int[] Dist;
    public readonly int[] Next;
    private readonly Grid _grid;
    private readonly bool _forHorde;
    private readonly MinHeap _heap;

    public FlowField(Grid grid, bool forHorde)
    {
        _grid = grid;
        _forHorde = forHorde;
        Dist = new int[grid.Cells.Length];
        Next = new int[grid.Cells.Length];
        _heap = new MinHeap(grid.Cells.Length);
    }

    /// <summary>Coût pour entrer dans une case, ou -1 si elle est infranchissable.</summary>
    private int EntryCost(int index)
    {
        switch (_grid.Cells[index])
        {
            case CellType.Rock:
            case CellType.Berries:
            case CellType.Tree:
            case CellType.Stone:
            case CellType.Gold:
                return -1;
            case CellType.Wall:
                // La horde peut « traverser » un mur en le détruisant : coût proportionnel à sa solidité.
                // Les unités du joueur montent sur leurs murs (escaliers, chemin de ronde).
                return _forHorde ? 200 + _grid.StructureHp[index] / 5 : 20;
            case CellType.Building:
                // Les bâtiments bloquent le joueur ; la horde peut les démolir pour passer.
                return _forHorde ? 400 : -1;
            case CellType.Gate:
                if (_forHorde) return 200 + _grid.StructureHp[index] / 5;
                return _grid.Open[index] ? 0 : -1;
            case CellType.Ditch: return 15;
            case CellType.Moat: return _forHorde ? 3000 : -1;
            case CellType.Drawbridge: return _grid.Open[index] ? 0 : (_forHorde ? 3000 : -1);
            case CellType.Stakes: return _forHorde ? 40 : 5;
            case CellType.Ford: return 8;
            case CellType.Site:
                CellType under = _grid.SiteUnder[index];
                return under == CellType.Water ? -1 : (under == CellType.Moat ? (_forHorde ? 3000 : -1) : 0);
            default: return 0;
        }
    }

    private bool BlocksCorner(int index)
    {
        CellType t = _grid.Cells[index];
        if (Grid.IsSolid(t) || t == CellType.Building) return true;
        if (_forHorde) return t == CellType.Wall || t == CellType.Core || t == CellType.Gate;
        return (t == CellType.Gate || t == CellType.Drawbridge) && !_grid.Open[index] || t == CellType.Moat;
    }

    private static readonly int[] Dx = { 1, -1, 0, 0, 1, 1, -1, -1 };
    private static readonly int[] Dy = { 0, 0, 1, -1, 1, -1, 1, -1 };
    private static readonly int[] StepCost = { 10, 10, 10, 10, 14, 14, 14, 14 };

    public void Build(List<int> goals)
    {
        int n = Dist.Length;
        for (int i = 0; i < n; i++) { Dist[i] = Unreachable; Next[i] = -1; }
        _heap.Clear();
        foreach (int g in goals)
        {
            Dist[g] = 0;
            _heap.Push(0, g);
        }

        int w = _grid.Width;
        while (_heap.Count > 0)
        {
            _heap.Pop(out int d, out int u);
            if (d != Dist[u]) continue;
            int entryU = EntryCost(u);
            if (entryU < 0) continue;
            int ux = u % w, uy = u / w;
            for (int k = 0; k < 8; k++)
            {
                int vx = ux + Dx[k], vy = uy + Dy[k];
                if (!_grid.InBounds(vx, vy)) continue;
                int v = vy * w + vx;
                if (EntryCost(v) < 0) continue;
                if (k >= 4)
                {
                    // Pas de diagonale qui coupe un coin bloqué (rocher, ou mur pour la horde).
                    if (BlocksCorner(uy * w + vx) || BlocksCorner(vy * w + ux)) continue;
                }
                // Une unité en v qui avance vers u paie le coût d'entrée de u.
                int nd = d + StepCost[k] + entryU;
                if (nd < Dist[v])
                {
                    Dist[v] = nd;
                    Next[v] = u;
                    _heap.Push(nd, v);
                }
            }
        }
    }

    /// <summary>Tas binaire minimal sur (distance, index) : les égalités sont départagées par l'index.</summary>
    private sealed class MinHeap
    {
        private long[] _items;
        public int Count;

        public MinHeap(int capacity) { _items = new long[capacity * 2 + 16]; }

        public void Clear() => Count = 0;

        public void Push(int dist, int index)
        {
            if (Count == _items.Length) System.Array.Resize(ref _items, _items.Length * 2);
            long key = ((long)dist << 24) | (uint)index;
            int i = Count++;
            _items[i] = key;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (_items[p] <= _items[i]) break;
                (_items[p], _items[i]) = (_items[i], _items[p]);
                i = p;
            }
        }

        public void Pop(out int dist, out int index)
        {
            long key = _items[0];
            dist = (int)(key >> 24);
            index = (int)(key & 0xFFFFFF);
            _items[0] = _items[--Count];
            int i = 0;
            while (true)
            {
                int l = 2 * i + 1, r = l + 1, m = i;
                if (l < Count && _items[l] < _items[m]) m = l;
                if (r < Count && _items[r] < _items[m]) m = r;
                if (m == i) break;
                (_items[m], _items[i]) = (_items[i], _items[m]);
                i = m;
            }
        }
    }
}
