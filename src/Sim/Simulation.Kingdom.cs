using System.Collections.Generic;

namespace Hexfort.Sim;

/// <summary>Un bâtiment posé sur la carte. Les bâtiments détruits restent dans la liste (Alive = false) pour garder les index stables.</summary>
public sealed class Building
{
    public int Type;
    public int CellX, CellY, Size;
    public int Level = 1;
    public int Hp, MaxHp;
    public int BuildTotalTicks, BuildRemainingTicks; // > 0 : en construction (en ticks de travail d'un seul paysan)
    public int BuildWork, BuildWorkTotal;              // travail restant / total, en ticks × 100
    public int Builders;                               // paysans au travail sur le chantier ce tick
    internal FlowField Field;                          // chemin des paysans vers le chantier
    public bool Alive = true;
    public readonly List<int> Queue = new List<int>();     // types d'unités en attente
    public readonly List<long> Progress = new List<long>(); // avancement de chaque unité de la file, en ticks × efficacité %
    public int Repairers;                                  // paysans qui réparent ce tick
    public readonly long[] RepairPaid = new long[4];       // reste de paiement de réparation (fractions)
    public int Occupants;                                  // unités postées (tours)
    public bool HasRally;
    public int RallyX, RallyY;                             // point de ralliement (mm)
    public int FoodLeft;                                   // ferme : nourriture restante avant de ressemer
    public int FieldVersion = -1, FieldTick = -1000;       // chemin vers le bâtiment (dépôts)
    public int RegrowCursor;

    public bool Built => BuildRemainingTicks == 0;
}

/// <summary>
/// Royaume du joueur : bâtiments, files de production, population, recherche, passage d'âge.
/// Tout est parcouru dans l'ordre des index (déterministe).
/// TODO multijoueur : un royaume par joueur (aujourd'hui un seul joueur).
/// </summary>
public sealed partial class Simulation
{
    public const int TechNone = 0, TechResearching = 1, TechDone = 2;

    public GameData Data { get; private set; }
    public readonly List<Building> Buildings = new List<Building>();
    public int Age = 1;
    public int AgeRemainingTicks;     // > 0 : passage d'âge en cours
    public int PopulationUsed;
    public int PopulationCap;
    public byte[] TechState = new byte[0];
    public int ActiveTech = -1;
    public int ResearchRemainingTicks;
    public int ResearchTotalTicks;
    public int[] BuildingLevel = new int[0]; // niveau recherché par type de bâtiment (1 à 3)

    /// <summary>Dernier message pour le joueur (refus, fin de recherche…). Clé de texte + valeur, traduits par l'interface.</summary>
    public string LastEventKey = "";
    public string LastEventArg = "";
    public int LastEventTick = -1000;

    private void InitKingdom(GameData data)
    {
        Data = data;
        if (data == null) return;
        TechState = new byte[data.Techs.Count];
        BuildingLevel = new int[data.Buildings.Count];
        for (int k = 0; k < BuildingLevel.Length; k++) BuildingLevel[k] = 1;
        RecomputeModifiers();
        if (data.CoreBuildingIndex >= 0)
        {
            CoreMaxHp = data.Buildings[data.CoreBuildingIndex].Hp[0];
            CoreHp = CoreMaxHp;
        }
    }

    private void Event(string key, string arg = "")
    {
        LastEventKey = key;
        LastEventArg = arg ?? "";
        LastEventTick = Tick;
    }

    // ------------------------------------------------------------------ Conditions

    public bool IsTechDone(int tech) => tech < 0 || (tech < TechState.Length && TechState[tech] == TechDone);

    public bool IsBuildingUnlocked(int type)
    {
        BuildingType b = Data.Buildings[type];
        return Age >= b.Age && IsTechDone(b.TechIndex) && b.Cost[0] != null;
    }

    public bool IsUnitUnlocked(int kind)
    {
        UnitDef def = UnitDefs.All[kind];
        return def.Team == Teams.Player && Age >= def.Age && IsTechDone(def.TechIndex);
    }

    public int[] BuildingCost(int type) => ScaledCost(Data.Buildings[type].Cost[BuildingLevel[type] - 1], false);

    /// <summary>Coût en points de recherche, avec le surcoût de l'option non choisie d'un choix exclusif.</summary>
    public int TechCost(int tech)
    {
        TechDef t = Data.Techs[tech];
        int cost = t.CostPr;
        if (t.ExclusiveIndex >= 0 && TechState[t.ExclusiveIndex] != TechNone)
            cost *= IsTechDone(Data.ArchivesTech) && Data.ArchivesTech >= 0 ? Data.ArchivesMultiplier : Data.ExclusiveMultiplier;
        return cost;
    }

    public bool CanResearch(int tech)
    {
        if (Data == null || tech < 0 || tech >= Data.Techs.Count) return false;
        TechDef t = Data.Techs[tech];
        return ActiveTech < 0 && TechState[tech] == TechNone && Age >= t.Age && IsTechDone(t.RequiresIndex)
               && ResearchPoints >= TechCost(tech);
    }

    private bool CanPay(int[] cost)
    {
        if (cost == null) return false;
        for (int r = 0; r < 4; r++) if (Resources[r] < cost[r]) return false;
        return true;
    }

    private void Pay(int[] cost)
    {
        for (int r = 0; r < 4; r++) Resources[r] -= cost[r];
    }

    // ------------------------------------------------------------------ Commandes

    private void ApplyPlaceBuilding(PlaceBuildingCommand cmd)
    {
        if (Data == null || cmd.BuildingType < 0 || cmd.BuildingType >= Data.Buildings.Count) return;
        int type = cmd.BuildingType;
        BuildingType bt = Data.Buildings[type];
        if (!IsBuildingUnlocked(type)) { Event("evt_verrouille", bt.Name); return; }
        int size = bt.SizeCells;
        for (int dy = 0; dy < size; dy++)
        for (int dx = 0; dx < size; dx++)
        {
            int x = cmd.CellX + dx, y = cmd.CellY + dy;
            if (!Grid.InBounds(x, y) || Grid.Cells[Grid.Index(x, y)] != CellType.Empty) { Event("evt_place_occupee", bt.Name); return; }
        }
        int[] cost = BuildingCost(type);
        if (!CanPay(cost)) { Event("evt_ressources", bt.Name); return; }
        Pay(cost);

        int level = BuildingLevel[type];
        var b = new Building
        {
            Type = type, CellX = cmd.CellX, CellY = cmd.CellY, Size = size, Level = level,
            MaxHp = bt.Hp[level - 1] * (100 + ModBuildingHp) / 100,
            BuildTotalTicks = System.Math.Max(1, bt.BuildTicks[level - 1]),
        };
        b.BuildRemainingTicks = b.BuildTotalTicks;
        b.BuildWorkTotal = b.BuildTotalTicks * 100;
        b.BuildWork = b.BuildWorkTotal;
        b.Hp = System.Math.Max(1, b.MaxHp / 10); // un chantier est fragile : il monte jusqu'à MaxHp pendant la construction
        int index = Buildings.Count;
        Buildings.Add(b);
        for (int dy = 0; dy < size; dy++)
        for (int dx = 0; dx < size; dx++)
        {
            int c = Grid.Index(cmd.CellX + dx, cmd.CellY + dy);
            Grid.Cells[c] = CellType.Building;
            Grid.BuildingAt[c] = index;
        }
        Grid.Version++;

        // Les unités qui se trouvaient sur l'emplacement sont posées juste à côté.
        for (int i = 0; i < HighWater; i++)
        {
            if (!Alive[i] || Grid.Cells[Grid.CellIndexAtMm(X[i], Y[i])] != CellType.Building) continue;
            int free = FreeCellAround(b);
            if (free < 0) continue;
            X[i] = Grid.CenterMmX(free); Y[i] = Grid.CenterMmY(free);
            PrevX[i] = X[i]; PrevY[i] = Y[i];
        }

        if (cmd.Builders != null) AssignBuilders(cmd.Builders, cmd.BuilderGenerations, index);
    }

    /// <summary>Construire un chantier, ou réparer un bâtiment abîmé.</summary>
    private void ApplyConstruct(ConstructCommand cmd)
    {
        if (cmd.Building < 0 || cmd.Building >= Buildings.Count) return;
        Building target = Buildings[cmd.Building];
        if (!target.Alive || (target.Built && target.Hp >= target.MaxHp)) return;
        AssignBuilders(cmd.Units, cmd.Generations, cmd.Building);
    }

    private void AssignBuilders(int[] units, int[] generations, int building)
    {
        for (int k = 0; k < units.Length; k++)
        {
            int i = units[k];
            if (!IsValidPlayerUnit(i, generations[k]) || !UnitDefs.All[Kind[i]].Builder) continue;
            _buildTarget[i] = building;
            WorkState[i] = WorkConstruct;
            Order[i] = 0;
        }
    }

    /// <summary>
    /// Paysan affecté à un chantier : il y va, puis travaille. Le chantier fini, il reprend sa récolte s'il en avait une.
    /// </summary>
    private void UpdateBuilder(int i, UnitDef def, int cell)
    {
        int index = _buildTarget[i];
        Building b = index >= 0 && index < Buildings.Count ? Buildings[index] : null;
        if (b == null || !b.Alive || (b.Built && b.Hp >= b.MaxHp))
        {
            _buildTarget[i] = -1;
            WorkState[i] = _harvestCell[i] >= 0 ? WorkToResource : WorkIdle;
            return;
        }
        // Au travail s'il touche le bâtiment (à 1,5 case de son bord).
        int left = b.CellX * Grid.CellMm, top = b.CellY * Grid.CellMm;
        int right = left + b.Size * Grid.CellMm, bottom = top + b.Size * Grid.CellMm;
        int dx = X[i] < left ? left - X[i] : (X[i] > right ? X[i] - right : 0);
        int dy = Y[i] < top ? top - Y[i] : (Y[i] > bottom ? Y[i] - bottom : 0);
        if (dx <= 1500 && dy <= 1500)
        {
            if (b.Built) b.Repairers++; else b.Builders++;
            return;
        }
        FlowField field = BuildingField(index, b);
        int next = field.Next[cell];
        if (next >= 0) MoveToward(i, def, Grid.CenterMmX(next), Grid.CenterMmY(next));
        else MoveToward(i, def, left + b.Size * Grid.CellMm / 2, top + b.Size * Grid.CellMm / 2);
    }

    private FlowField BuildingField(int index, Building b)
    {
        if (b.Field != null) return b.Field;
        var goals = new List<int>();
        for (int y = b.CellY - 1; y <= b.CellY + b.Size; y++)
        for (int x = b.CellX - 1; x <= b.CellX + b.Size; x++)
        {
            int c = Free(x, y);
            if (c >= 0) goals.Add(c);
        }
        b.Field = _fieldPool.Count > 0 ? _fieldPool.Pop() : new FlowField(Grid, false);
        b.Field.Build(goals);
        return b.Field;
    }

    private void ReleaseBuildingField(Building b)
    {
        if (b.Field == null) return;
        _fieldPool.Push(b.Field);
        b.Field = null;
    }

    private void ApplyTrainUnits(TrainUnitsCommand cmd)
    {
        if (Data == null || cmd.Building < 0 || cmd.Building >= Buildings.Count) return;
        Building b = Buildings[cmd.Building];
        if (!b.Alive || !b.Built) return;
        BuildingType bt = Data.Buildings[b.Type];
        if (System.Array.IndexOf(bt.Produces, cmd.Kind) < 0) return;
        UnitDef def = UnitDefs.All[cmd.Kind];
        if (!IsUnitUnlocked(cmd.Kind)) { Event("evt_verrouille", def.Name); return; }
        for (int n = 0; n < cmd.Count; n++)
        {
            if (b.Queue.Count >= Data.MaxQueue) { Event("evt_file_pleine", bt.Name); return; }
            if (def.Unique && CountUnitsAndQueued(cmd.Kind) > 0) { Event("evt_unique", def.Name); return; }
            int[] cost = UnitCost(cmd.Kind);
            if (!CanPay(cost)) { Event("evt_ressources", def.Name); return; }
            Pay(cost);
            b.Queue.Add(cmd.Kind);
            b.Progress.Add(0);
        }
    }

    private int CountUnitsAndQueued(int kind)
    {
        int n = 0;
        for (int i = 0; i < HighWater; i++) if (Alive[i] && Kind[i] == kind) n++;
        foreach (Building b in Buildings) if (b.Alive) foreach (int q in b.Queue) if (q == kind) n++;
        return n;
    }

    private void ApplyStartResearch(StartResearchCommand cmd)
    {
        if (!CanResearch(cmd.Tech)) { Event("evt_recherche_impossible", Data != null && cmd.Tech >= 0 && cmd.Tech < Data.Techs.Count ? Data.Techs[cmd.Tech].Name : ""); return; }
        ResearchPoints -= TechCost(cmd.Tech);
        TechState[cmd.Tech] = TechResearching;
        ActiveTech = cmd.Tech;
        ResearchTotalTicks = System.Math.Max(1, Data.Techs[cmd.Tech].DurationTicks * 100 / System.Math.Max(10, 100 + ModResearch));
        ResearchRemainingTicks = ResearchTotalTicks;
    }

    private void ApplyAdvanceAge()
    {
        if (Data == null || AgeRemainingTicks > 0 || Age >= Data.Ages.Length) return;
        AgeDef next = Data.Ages[Age]; // Ages[0] = âge I, donc Ages[Age] = âge suivant
        if (!CanPay(next.Cost)) { Event("evt_ressources", next.Name); return; }
        Pay(next.Cost);
        AgeRemainingTicks = System.Math.Max(1, next.DurationTicks);
    }

    // ------------------------------------------------------------------ Mise à jour (une fois par tick)

    private void UpdateKingdom()
    {
        if (Data == null) return;

        // Passage d'âge.
        if (AgeRemainingTicks > 0 && --AgeRemainingTicks == 0)
        {
            Age++;
            Event("evt_age", Data.Ages[Age - 1].Name);
        }

        // Recherche.
        if (ActiveTech >= 0 && --ResearchRemainingTicks <= 0)
        {
            int done = ActiveTech;
            ActiveTech = -1;
            TechState[done] = TechDone;
            CompleteTech(done);
            RecomputeModifiers();
            Event("evt_recherche_finie", Data.Techs[done].Name);
        }

        // Bâtiments : construction, puis production.
        int cap = Data.StartPopulationBonus;
        if (Data.CoreBuildingIndex >= 0) cap += Data.Buildings[Data.CoreBuildingIndex].Population[BuildingLevel[Data.CoreBuildingIndex] - 1];
        for (int k = 0; k < Buildings.Count; k++)
        {
            Building b = Buildings[k];
            if (!b.Alive) continue;
            BuildingType bt = Data.Buildings[b.Type];
            if (b.BuildRemainingTicks > 0)
            {
                // Le chantier n'avance qu'avec des paysans : le premier compte pour 100 %, chacun des suivants
                // ajoute BuilderBonusPercent, jusqu'à MaxBuilders paysans.
                int builders = System.Math.Min(b.Builders, Data.MaxBuilders);
                b.Builders = 0;
                if (builders == 0) continue;
                int work = (100 + (builders - 1) * Data.BuilderBonusPercent) * (100 + ModBuild) / 100;
                work = System.Math.Min(work, b.BuildWork);
                b.BuildWork -= work;
                b.Hp = System.Math.Min(b.MaxHp, b.Hp + (int)System.Math.Max(1L, (long)b.MaxHp * 9 / 10 * work / b.BuildWorkTotal));
                b.BuildRemainingTicks = (b.BuildWork + 99) / 100;
                if (b.BuildWork == 0)
                {
                    b.BuildRemainingTicks = 0;
                    b.Hp = System.Math.Max(b.Hp, b.MaxHp * 9 / 10);
                    ReleaseBuildingField(b);
                    b.FoodLeft = bt.FarmStock;
                    Event("evt_construit", bt.Name);
                }
                continue;
            }
            cap += bt.Population[b.Level - 1];
            UpdateBuildingEconomy(b, bt);
            UpdateRepair(b, bt);
            UpdateProduction(k, b, bt);
        }
        PopulationCap = cap * (100 + ModPopulation) / 100;
        UpdateGlobalRegrow();
    }

    /// <summary>
    /// Production : les premières unités de la file avancent en même temps, autant que le bâtiment a
    /// d'emplacements à son niveau (1, puis 2 et 3 grâce aux recherches d'amélioration).
    /// </summary>
    private void UpdateProduction(int index, Building b, BuildingType bt)
    {
        int slots = bt.ProductionSlots[b.Level - 1];
        for (int q = 0; q < b.Queue.Count && q < slots; q++)
        {
            UnitDef def = UnitDefs.All[b.Queue[q]];
            long needed = (long)System.Math.Max(1, def.TrainTicks) * 100;
            if (b.Progress[q] < needed)
            {
                int train = ModTrain.Length > b.Queue[q] ? ModTrain[b.Queue[q]] : 0;
                b.Progress[q] += bt.EfficiencyPercent[b.Level - 1] * (100 + train) / 100;
                continue;
            }
            // Prête : il faut de la place dans la population (seules les maisons et le centre-ville la font monter).
            if (def.Population > 0 && PopulationUsed + def.Population > PopulationCap) continue;
            int cell = FreeCellAround(b);
            if (cell < 0) continue;
            int unit = SpawnUnit((UnitKind)b.Queue[q], Grid.CenterMmX(cell), Grid.CenterMmY(cell));
            if (unit >= 0 && b.HasRally) { _hasSlot[unit] = true; _slotX[unit] = b.RallyX; _slotY[unit] = b.RallyY; }
            b.Queue.RemoveAt(q);
            b.Progress.RemoveAt(q);
            q--;
        }
    }

    /// <summary>
    /// Réparation : les paysans au contact rendent des PV à la vitesse de construction, et le joueur paie
    /// la moitié du prix de construction au prorata des PV rendus. Sans ressources, la réparation s'arrête.
    /// </summary>
    private void UpdateRepair(Building b, BuildingType bt)
    {
        int repairers = System.Math.Min(b.Repairers, Data.MaxBuilders);
        b.Repairers = 0;
        if (repairers == 0 || b.Hp >= b.MaxHp) return;
        int work = 100 + (repairers - 1) * Data.BuilderBonusPercent;
        long hp = System.Math.Max(1L, (long)b.MaxHp * work / ((long)System.Math.Max(1, b.BuildTotalTicks) * 100));
        hp = System.Math.Min(hp, b.MaxHp - b.Hp);
        int[] cost = bt.Cost[b.Level - 1];
        if (cost != null)
        {
            // Montant dû en fractions : coût × PV / (2 × PV max) ; on ne paie que les unités entières.
            long denom = 2L * b.MaxHp;
            var due = new int[4];
            for (int r = 0; r < 4; r++) due[r] = (int)((b.RepairPaid[r] + cost[r] * hp) / denom);
            for (int r = 0; r < 4; r++) if (Resources[r] < due[r]) return;
            for (int r = 0; r < 4; r++)
            {
                Resources[r] -= due[r];
                b.RepairPaid[r] = b.RepairPaid[r] + cost[r] * hp - due[r] * denom;
            }
        }
        b.Hp += (int)hp;
    }

    /// <summary>Première case libre sur le pourtour du bâtiment, en commençant par le côté sud (vers le joueur).</summary>
    private int FreeCellAround(Building b)
    {
        for (int ring = 1; ring <= 3; ring++)
        {
            int x0 = b.CellX - ring, y0 = b.CellY - ring, x1 = b.CellX + b.Size - 1 + ring, y1 = b.CellY + b.Size - 1 + ring;
            for (int x = x0; x <= x1; x++) { int c = Free(x, y1); if (c >= 0) return c; }
            for (int y = y0; y <= y1; y++) { int c = Free(x1, y); if (c >= 0) return c; }
            for (int y = y0; y <= y1; y++) { int c = Free(x0, y); if (c >= 0) return c; }
            for (int x = x0; x <= x1; x++) { int c = Free(x, y0); if (c >= 0) return c; }
        }
        return -1;
    }

    private int Free(int x, int y)
    {
        if (!Grid.InBounds(x, y)) return -1;
        int c = Grid.Index(x, y);
        return Grid.Cells[c] == CellType.Empty ? c : -1;
    }

    /// <summary>Effets d'une recherche terminée. Les améliorations de bâtiment s'appliquent à tous les bâtiments du type.</summary>
    private void CompleteTech(int tech)
    {
        TechDef t = Data.Techs[tech];
        if (t.BuildingIndex >= 0 && t.Level > BuildingLevel[t.BuildingIndex])
        {
            int type = t.BuildingIndex;
            BuildingLevel[type] = t.Level;
            int newMax = Data.Buildings[type].Hp[t.Level - 1] * (100 + ModBuildingHp) / 100;
            foreach (Building b in Buildings)
            {
                if (!b.Alive || b.Type != type) continue;
                b.Hp = (int)((long)b.Hp * newMax / System.Math.Max(1, b.MaxHp)); // même part de vie qu'avant
                b.MaxHp = newMax;
                b.Level = t.Level;
            }
            if (type == Data.CoreBuildingIndex)
            {
                CoreHp = (int)((long)CoreHp * newMax / System.Math.Max(1, CoreMaxHp));
                CoreMaxHp = newMax;
            }
        }
        // TODO : traduire les effets des autres technologies (texte de techs.json) en modificateurs chiffrés.
    }

    // ------------------------------------------------------------------ Dégâts aux bâtiments

    private void DamageBuilding(int index, int damage)
    {
        if (index < 0 || index >= Buildings.Count) return;
        Building b = Buildings[index];
        if (!b.Alive) return;
        b.Hp -= damage;
        if (b.Hp > 0) return;
        b.Alive = false;
        for (int i = 0; i < HighWater; i++) if (_post[i] == index) Unpost(i);
        b.Queue.Clear();
        b.Progress.Clear();
        ReleaseBuildingField(b);
        for (int dy = 0; dy < b.Size; dy++)
        for (int dx = 0; dx < b.Size; dx++)
        {
            int c = Grid.Index(b.CellX + dx, b.CellY + dy);
            if (Grid.BuildingAt[c] != index) continue;
            Grid.Cells[c] = CellType.Empty;
            Grid.BuildingAt[c] = -1;
        }
        Grid.Version++;
        Event("evt_detruit", Data.Buildings[b.Type].Name);
    }

    private long KingdomHash(long h)
    {
        h = h * 31 + Age;
        h = h * 31 + AgeRemainingTicks;
        h = h * 31 + PopulationUsed;
        h = h * 31 + ActiveTech;
        h = h * 31 + ResearchPoints;
        for (int r = 0; r < 4; r++) h = h * 31 + Resources[r];
        foreach (Building b in Buildings)
        {
            h = h * 31 + (b.Alive ? b.Hp : -1);
            h = h * 31 + b.Queue.Count;
            foreach (long p in b.Progress) h = h * 31 + p;
            h = h * 31 + b.BuildWork;
        }
        return h;
    }
}
