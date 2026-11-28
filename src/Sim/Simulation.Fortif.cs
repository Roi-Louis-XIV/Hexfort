using System.Collections.Generic;

namespace Hexfort.Sim;

/// <summary>
/// Fortifications case par case (murs, portes, fossés, douves, ponts, ponts-levis, pieux, pièges, talus),
/// posées en chantier puis bâties par les paysans ; portes et ponts-levis ; amélioration des murs ; terrain (rivière, gués, collines).
/// </summary>
public sealed partial class Simulation
{
    /// <summary>Un lot de chantiers confié à des paysans (une ligne de mur…).</summary>
    private sealed class SiteJob
    {
        public readonly List<int> Cells = new List<int>();
        public FlowField Field;
        public int FieldVersion = -1;
        public int FieldTick = -1000;
    }

    private readonly List<SiteJob> _siteJobs = new List<SiteJob>();
    private readonly int[] _siteJob = new int[MaxUnits];
    public bool GatesOpen = true;

    public bool IsFortUnlocked(int fort)
    {
        if (Data == null || fort < 0 || fort >= Data.Forts.Count) return false;
        FortType ft = Data.Forts[fort];
        return Age >= ft.Age && IsTechDone(ft.TechIndex);
    }

    private bool CanHostFort(FortType ft, int c)
    {
        CellType t = Grid.Cells[c];
        if (ft.Cell == CellType.Bridge || ft.Cell == CellType.Drawbridge) return t == CellType.Water || t == CellType.Moat;
        if (ft.Cell == CellType.Gate) return t == CellType.Empty || t == CellType.Wall;
        if (ft.RaisesHeight) return t == CellType.Empty && Grid.Height[c] < 3;
        return t == CellType.Empty;
    }

    private void ApplyBuildFort(BuildFortCommand cmd)
    {
        if (!IsFortUnlocked(cmd.FortType)) { Event("evt_verrouille", Data != null && cmd.FortType >= 0 && cmd.FortType < Data.Forts.Count ? Data.Forts[cmd.FortType].Name : ""); return; }
        FortType ft = Data.Forts[cmd.FortType];
        int[] cost = ScaledCost(ft.Cost, false);
        var job = new SiteJob();
        foreach (int c in cmd.Cells)
        {
            if (c < 0 || c >= Grid.Cells.Length || !CanHostFort(ft, c)) continue;
            if (!CanPay(cost)) { Event("evt_ressources", ft.Name); break; }
            Pay(cost);
            Grid.SiteUnder[c] = Grid.Cells[c];
            Grid.Cells[c] = CellType.Site;
            Grid.Fort[c] = (short)ft.Index;
            Grid.SiteWork[c] = ft.BuildTicks * 100;
            job.Cells.Add(c);
        }
        if (job.Cells.Count == 0) return;
        Grid.Version++;
        if (cmd.Builders != null && cmd.Builders.Length > 0) AssignSiteJob(job, cmd.Builders, cmd.BuilderGenerations);
    }

    private void ApplyConstructSites(ConstructSitesCommand cmd)
    {
        if (cmd.Cell < 0 || cmd.Cell >= Grid.Cells.Length) return;
        var job = new SiteJob();
        int cx = Grid.CellX(cmd.Cell), cy = Grid.CellY(cmd.Cell);
        for (int y = cy - 12; y <= cy + 12; y++)
        for (int x = cx - 12; x <= cx + 12; x++)
            if (Grid.InBounds(x, y) && Grid.Cells[Grid.Index(x, y)] == CellType.Site) job.Cells.Add(Grid.Index(x, y));
        if (job.Cells.Count > 0) AssignSiteJob(job, cmd.Units, cmd.Generations);
    }

    private void AssignSiteJob(SiteJob job, int[] units, int[] generations)
    {
        int index = _siteJobs.Count;
        _siteJobs.Add(job);
        for (int k = 0; k < units.Length; k++)
        {
            int i = units[k];
            if (!IsValidPlayerUnit(i, generations[k]) || !UnitDefs.All[Kind[i]].Builder) continue;
            _siteJob[i] = index;
            WorkState[i] = WorkFortSite;
            Order[i] = 0;
        }
    }

    /// <summary>Paysan sur un lot de chantiers : il va au plus proche, le bâtit, puis passe au suivant.</summary>
    private void UpdateSiteWorker(int i, UnitDef def, int cell)
    {
        int jobIndex = _siteJob[i];
        SiteJob job = jobIndex >= 0 && jobIndex < _siteJobs.Count ? _siteJobs[jobIndex] : null;
        int best = -1;
        long bestD2 = long.MaxValue;
        if (job != null)
            foreach (int c in job.Cells)
            {
                if (Grid.Cells[c] != CellType.Site) continue;
                long dx = Grid.CenterMmX(c) - X[i], dy = Grid.CenterMmY(c) - Y[i];
                long d2 = dx * dx + dy * dy;
                if (d2 < bestD2) { bestD2 = d2; best = c; }
            }
        if (best < 0)
        {
            if (job != null) ReleaseJobField(job);
            _siteJob[i] = -1;
            WorkState[i] = _harvestCell[i] >= 0 ? WorkToResource : WorkIdle;
            return;
        }
        if (bestD2 <= 1600L * 1600L)
        {
            int work = 100 * (100 + ModBuild) / 100;
            Grid.SiteWork[best] -= work;
            if (Grid.SiteWork[best] <= 0) CompleteSite(best);
            return;
        }
        FlowField field = JobField(job);
        int next = field.Next[cell];
        if (next >= 0) MoveToward(i, def, Grid.CenterMmX(next), Grid.CenterMmY(next));
        else MoveToward(i, def, Grid.CenterMmX(best), Grid.CenterMmY(best));
    }

    private FlowField JobField(SiteJob job)
    {
        if (job.Field != null && (job.FieldVersion == Grid.Version || Tick - job.FieldTick < 20)) return job.Field;
        var goals = new List<int>();
        foreach (int c in job.Cells)
        {
            if (Grid.Cells[c] != CellType.Site) continue;
            CellType under = Grid.SiteUnder[c];
            if (under != CellType.Water && under != CellType.Moat) { goals.Add(c); continue; }
            // Pont : on travaille depuis la rive.
            int cx = Grid.CellX(c), cy = Grid.CellY(c);
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int f = Free(cx + dx, cy + dy);
                if (f >= 0) goals.Add(f);
            }
        }
        if (goals.Count == 0) goals.Add(job.Cells[0]);
        if (job.Field == null) job.Field = _fieldPool.Count > 0 ? _fieldPool.Pop() : new FlowField(Grid, false);
        job.Field.Build(goals);
        job.FieldVersion = Grid.Version;
        job.FieldTick = Tick;
        return job.Field;
    }

    private void ReleaseJobField(SiteJob job)
    {
        if (job.Field == null) return;
        _fieldPool.Push(job.Field);
        job.Field = null;
    }

    private void CompleteSite(int c)
    {
        FortType ft = Data.Forts[Grid.Fort[c]];
        Grid.SiteWork[c] = 0;
        if (ft.RaisesHeight)
        {
            Grid.Cells[c] = Grid.SiteUnder[c];
            Grid.Height[c]++;
            Grid.Fort[c] = -1;
        }
        else
        {
            Grid.Cells[c] = ft.Cell;
            int hp = ft.Hp;
            if (ft.Cell == CellType.Wall || ft.Cell == CellType.Gate || ft.Cell == CellType.Bridge || ft.Cell == CellType.Drawbridge)
                hp = hp * (100 + ModWallHp) / 100;
            Grid.StructureHp[c] = hp;
            Grid.StructureMax[c] = hp;
            Grid.Open[c] = ft.Cell == CellType.Drawbridge || (ft.Cell == CellType.Gate && GatesOpen);
        }
        Grid.Version++;
    }

    private void ApplyToggleGates(ToggleGatesCommand cmd)
    {
        GatesOpen = cmd.Open;
        for (int c = 0; c < Grid.Cells.Length; c++)
            if (Grid.Cells[c] == CellType.Gate || Grid.Cells[c] == CellType.Drawbridge) Grid.Open[c] = cmd.Open;
        Grid.Version++;
    }

    /// <summary>Murs et portes : passage au palier suivant de la même famille, en payant la différence de prix.</summary>
    private void ApplyUpgradeWalls(UpgradeWallsCommand cmd)
    {
        if (Data == null) return;
        foreach (int c in cmd.Cells)
        {
            if (c < 0 || c >= Grid.Cells.Length) continue;
            CellType t = Grid.Cells[c];
            if ((t != CellType.Wall && t != CellType.Gate) || Grid.Fort[c] < 0) continue;
            FortType cur = Data.Forts[Grid.Fort[c]];
            FortType next = null;
            foreach (FortType f in Data.Forts)
                if (f.Family == cur.Family && f.Tier == cur.Tier + 1 && cur.Family != null) { next = f; break; }
            if (next == null || !IsFortUnlocked(next.Index)) continue;
            var diff = new int[4];
            for (int r = 0; r < 4; r++) diff[r] = System.Math.Max(0, next.Cost[r] - cur.Cost[r]);
            diff = ScaledCost(diff, false);
            if (!CanPay(diff)) { Event("evt_ressources", next.Name); return; }
            Pay(diff);
            int newMax = next.Hp * (100 + ModWallHp) / 100;
            Grid.StructureHp[c] += System.Math.Max(0, newMax - Grid.StructureMax[c]);
            Grid.StructureMax[c] = newMax;
            Grid.Fort[c] = (short)next.Index;
        }
        Grid.Version++;
    }

    private int FortIndex(string id)
    {
        if (Data == null) return -1;
        foreach (FortType f in Data.Forts) if (f.Id == id) return f.Index;
        return -1;
    }

    // ------------------------------------------------------------------ Terrain

    /// <summary>
    /// Rivière qui traverse la carte loin du centre-ville, avec quelques gués ; collines (bonus de portée) ;
    /// portes dans l'enceinte de départ. Tout est tiré avec le générateur de la partie : identique sur tous les PC.
    /// </summary>
    private void GenerateTerrain()
    {
        int c = MapSize / 2;
        if (Data != null)
        {
            // L'enceinte de départ est en pierre, avec une porte de 2 cases au milieu de chaque côté.
            int stone = FortIndex("mur_pierre"), gate = FortIndex("porte_bois");
            for (int k = 0; k < Grid.Cells.Length; k++)
                if (Grid.Cells[k] == CellType.Wall && stone >= 0) Grid.Fort[k] = (short)stone;
            int h = WallRingHalfCells;
            int[] gx = { c - 1, c, c - 1, c, c - h, c - h, c + h - 1, c + h - 1 };
            int[] gy = { c - h, c - h, c + h - 1, c + h - 1, c - 1, c, c - 1, c };
            for (int k = 0; k < gx.Length && gate >= 0; k++)
            {
                int idx = Grid.Index(gx[k], gy[k]);
                Grid.Cells[idx] = CellType.Gate;
                Grid.Fort[idx] = (short)gate;
                Grid.StructureHp[idx] = Grid.StructureMax[idx] = System.Math.Max(1, Data.Forts[gate].Hp);
                Grid.Open[idx] = true;
            }

            if (Data.River)
            {
                // Rivière d'ouest en est, au nord ou au sud de la base, qui serpente.
                bool north = _rng.Range(0, 2) == 0;
                int y = north ? _rng.Range(20, c - 40) : _rng.Range(c + 40, MapSize - 20);
                var fordX = new int[System.Math.Max(0, Data.Fords)];
                for (int f = 0; f < fordX.Length; f++) fordX[f] = (f + 1) * MapSize / (fordX.Length + 1) + _rng.Range(-8, 9);
                for (int x = 0; x < MapSize; x++)
                {
                    if (x % 6 == 0) y = SimMath.Clamp(y + _rng.Range(-1, 2), north ? 12 : c + 36, north ? c - 36 : MapSize - 12);
                    bool ford = false;
                    foreach (int fx in fordX) if (SimMath.Abs(x - fx) <= 2) ford = true;
                    for (int w = 0; w < 3; w++)
                    {
                        int idx = Grid.Index(x, y + w);
                        CellType t = Grid.Cells[idx];
                        if (t == CellType.Empty || t == CellType.Rock || Grid.IsResourceType(t)) { Grid.Cells[idx] = ford ? CellType.Ford : CellType.Water; Grid.Resource[idx] = 0; }
                    }
                }
            }

            // Collines : hauteur 1 ou 2, loin de l'enceinte.
            for (int k = 0; k < Data.Hills * SimMath.Clamp(MapSize * MapSize / (256 * 256), 1, 16); k++)
            {
                int hx = _rng.Range(8, MapSize - 8), hy = _rng.Range(8, MapSize - 8);
                if (SimMath.Abs(hx - c) < 26 && SimMath.Abs(hy - c) < 26) continue;
                int r = _rng.Range(3, 7);
                for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    int d2 = dx * dx + dy * dy;
                    if (d2 > r * r || !Grid.InBounds(hx + dx, hy + dy)) continue;
                    int idx = Grid.Index(hx + dx, hy + dy);
                    if (Grid.Cells[idx] == CellType.Water || Grid.Cells[idx] == CellType.Ford) continue;
                    Grid.Height[idx] = (byte)(d2 * 4 < r * r ? 2 : 1);
                }
            }
        }
        // Mémorise les ressources d'origine (repousse des forêts et des baies).
        for (int k = 0; k < Grid.Cells.Length; k++)
            Grid.Original[k] = Grid.IsResourceType(Grid.Cells[k]) ? Grid.Cells[k] : CellType.Empty;
    }
}
