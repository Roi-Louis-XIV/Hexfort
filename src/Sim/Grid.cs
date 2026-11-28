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
    Building = 8, // bâtiment du joueur (voir Grid.BuildingAt)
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
        for (int i = 0; i < BuildingAt.Length; i++) BuildingAt[i] = -1;
    }

    public static bool IsResourceType(CellType t) => t >= CellType.Berries && t <= CellType.Gold;
    public bool IsResource(int index) => index >= 0 && IsResourceType(Cells[index]);

    /// <summary>Case infranchissable pour tout le monde (rocher ou ressource).</summary>
    public static bool IsSolid(CellType t) => t == CellType.Rock || IsResourceType(t);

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
        Version++;
        return true;
    }

    public void DestroyWall(int index)
    {
        if (Cells[index] != CellType.Wall) return;
        Cells[index] = CellType.Empty;
        StructureHp[index] = 0;
        Version++;
    }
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
            default: return 0;
        }
    }

    private bool BlocksCorner(int index)
    {
        CellType t = _grid.Cells[index];
        if (Grid.IsSolid(t) || t == CellType.Building) return true;
        return _forHorde && (t == CellType.Wall || t == CellType.Core);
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
