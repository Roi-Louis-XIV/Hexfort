namespace Hexfort.Sim;

/// <summary>
/// Économie avancée : dépôts (le paysan rapporte au plus proche qui accepte sa ressource), fermes,
/// repousse des forêts et des baies, production passive, bonus de récolte et de transport.
/// </summary>
public sealed partial class Simulation
{
    private readonly int[] _farm = new int[MaxUnits];   // ferme du paysan (index de bâtiment) ou -1
    private readonly int[] _depot = new int[MaxUnits];  // dépôt choisi : index de bâtiment, -1 centre-ville
    private int _regrowTick;

    private void ResetEconomyState(int i)
    {
        _farm[i] = -1;
        _depot[i] = -1;
        _siteJob[i] = -1;
    }

    private int CarryCap() => CarryCapacity * (100 + ModCarry) / 100;

    private int GatherTicksFor(byte resource)
    {
        int pct = 100 + ModGather[resource];
        return System.Math.Max(1, GatherTicks * 100 / System.Math.Max(10, pct));
    }

    // ------------------------------------------------------------------ Dépôts

    /// <summary>Dépôt le plus proche qui accepte la ressource portée (bâtiment terminé), sinon le centre-ville.</summary>
    private int NearestDepot(int i)
    {
        if (Data == null) return -1;
        byte r = CarryKind[i];
        long best = SimMath.Abs(X[i] - CoreCenterXMm) + SimMath.Abs(Y[i] - CoreCenterYMm);
        int bestIndex = -1;
        for (int k = 0; k < Buildings.Count; k++)
        {
            Building b = Buildings[k];
            if (!b.Alive || !b.Built || !Data.Buildings[b.Type].Depot[r]) continue;
            int bx = (b.CellX * 2 + b.Size) * Grid.CellMm / 2, by = (b.CellY * 2 + b.Size) * Grid.CellMm / 2;
            long d = SimMath.Abs(X[i] - bx) + SimMath.Abs(Y[i] - by);
            if (d < best) { best = d; bestIndex = k; }
        }
        return bestIndex;
    }

    private bool TouchesBuilding(int i, Building b, int marginMm)
    {
        int left = b.CellX * Grid.CellMm, top = b.CellY * Grid.CellMm;
        int right = left + b.Size * Grid.CellMm, bottom = top + b.Size * Grid.CellMm;
        int dx = X[i] < left ? left - X[i] : (X[i] > right ? X[i] - right : 0);
        int dy = Y[i] < top ? top - Y[i] : (Y[i] > bottom ? Y[i] - bottom : 0);
        return dx <= marginMm && dy <= marginMm;
    }

    /// <summary>Chemin vers un bâtiment, recalculé quand la carte a changé (au plus une fois par seconde).</summary>
    private FlowField PathTo(int index, Building b)
    {
        if (b.Field != null && (b.FieldVersion == Grid.Version || Tick - b.FieldTick < 20)) return b.Field;
        ReleaseBuildingField(b);
        FlowField f = BuildingField(index, b);
        b.FieldVersion = Grid.Version;
        b.FieldTick = Tick;
        return f;
    }

    private void ReturnToDepot(int i, UnitDef def, int cell, bool resourceLeft)
    {
        if (((i + Tick) & 31) == 0 || _depot[i] >= Buildings.Count || (_depot[i] >= 0 && !Buildings[_depot[i]].Alive))
            _depot[i] = NearestDepot(i);
        int d = _depot[i];
        bool arrived;
        if (d < 0) arrived = _coreField.Dist[cell] <= 14;
        else arrived = TouchesBuilding(i, Buildings[d], 1500);

        if (arrived)
        {
            Resources[CarryKind[i]] += Carry[i];
            Carry[i] = 0;
            if (_farm[i] >= 0) WorkState[i] = WorkFarm;
            else if (resourceLeft || RetargetHarvest(i)) WorkState[i] = WorkToResource;
            else WorkState[i] = WorkIdle;
            return;
        }
        if (d < 0)
        {
            int toCore = _coreField.Next[cell];
            if (toCore >= 0) MoveToward(i, def, Grid.CenterMmX(toCore), Grid.CenterMmY(toCore));
            else MoveToward(i, def, CoreCenterXMm, CoreCenterYMm);
        }
        else
        {
            Building b = Buildings[d];
            int next = PathTo(d, b).Next[cell];
            if (next >= 0) MoveToward(i, def, Grid.CenterMmX(next), Grid.CenterMmY(next));
            else MoveToward(i, def, (b.CellX * 2 + b.Size) * Grid.CellMm / 2, (b.CellY * 2 + b.Size) * Grid.CellMm / 2);
        }
    }

    // ------------------------------------------------------------------ Fermes

    private void ApplyFarm(HarvestCommand cmd)
    {
        int index = Grid.BuildingAt[cmd.Cell];
        if (index < 0 || index >= Buildings.Count || Data == null) return;
        Building b = Buildings[index];
        if (!b.Alive || Data.Buildings[b.Type].FarmStock <= 0) return;
        for (int k = 0; k < cmd.Units.Length; k++)
        {
            int i = cmd.Units[k];
            if (!IsValidPlayerUnit(i, cmd.Generations[k]) || Kind[i] != (byte)UnitKind.Peasant) continue;
            _farm[i] = index;
            _harvestCell[i] = -1;
            WorkState[i] = WorkFarm;
            Order[i] = 0;
        }
    }

    /// <summary>Paysan à la ferme : il cultive, rapporte la nourriture, revient. Une ferme épuisée se ressème avec du bois.</summary>
    private void UpdateFarmer(int i, UnitDef def, int cell)
    {
        int index = _farm[i];
        Building b = index >= 0 && index < Buildings.Count ? Buildings[index] : null;
        if (b == null || !b.Alive) { _farm[i] = -1; WorkState[i] = Carry[i] > 0 ? WorkToCore : WorkIdle; return; }
        if (!b.Built) return;
        if (!TouchesBuilding(i, b, 1500))
        {
            int next = PathTo(index, b).Next[cell];
            if (next >= 0) MoveToward(i, def, Grid.CenterMmX(next), Grid.CenterMmY(next));
            return;
        }
        if (Cooldown[i] > 0) return;
        BuildingType bt = Data.Buildings[b.Type];
        if (b.FoodLeft <= 0 && !FarmInfinite)
        {
            // Ressemer automatiquement si le bois le permet.
            var cost = new int[] { 0, bt.FarmReplantWood, 0, 0 };
            if (!CanPay(cost)) return;
            Pay(cost);
            b.FoodLeft = bt.FarmStock;
        }
        byte food = (byte)ResourceKind.Food;
        if (Carry[i] > 0 && CarryKind[i] != food) Carry[i] = 0;
        CarryKind[i] = food;
        Carry[i]++;
        if (!FarmInfinite) b.FoodLeft--;
        Cooldown[i] = GatherTicksFor(food) * 100 / System.Math.Max(1, bt.EfficiencyPercent[b.Level - 1]);
        if (Carry[i] >= CarryCap()) WorkState[i] = WorkToCore;
    }

    // ------------------------------------------------------------------ Repousse et production passive

    /// <summary>Appelé une fois par tick pour chaque bâtiment terminé.</summary>
    private void UpdateBuildingEconomy(Building b, BuildingType bt)
    {
        if (bt.RegrowTicks > 0 && Tick % bt.RegrowTicks == 0) RegrowAround(b, bt);
        if (bt.PassivePerMinute != null && Tick % (6 * TicksPerSecond) == 0)
            for (int r = 0; r < 4; r++) Resources[r] += bt.PassivePerMinute[r] / 10;
    }

    /// <summary>Fait repousser une case de forêt (ou de baies) coupée autour du bâtiment, en balayant la zone dans l'ordre.</summary>
    private void RegrowAround(Building b, BuildingType bt)
    {
        int r = bt.RegrowRadius;
        int side = 2 * r + b.Size;
        int area = side * side;
        for (int n = 0; n < area; n++)
        {
            b.RegrowCursor = (b.RegrowCursor + 1) % area;
            int x = b.CellX - r + b.RegrowCursor % side, y = b.CellY - r + b.RegrowCursor / side;
            if (!Grid.InBounds(x, y)) continue;
            int c = Grid.Index(x, y);
            if (Grid.Cells[c] != CellType.Empty || Grid.Original[c] != bt.RegrowCell) continue;
            Grid.PlaceResource(c, bt.RegrowCell, ResourceAmountByType[(int)bt.RegrowCell]);
            Grid.Version++;
            return;
        }
    }

    /// <summary>Gestion durable : de temps en temps, une case de forêt coupée repousse n'importe où sur la carte.</summary>
    private void UpdateGlobalRegrow()
    {
        if (!ForestsRegrow || Tick - _regrowTick < 10 * TicksPerSecond) return;
        _regrowTick = Tick;
        for (int tries = 0; tries < 40; tries++)
        {
            int c = _rng.Range(0, Grid.Cells.Length);
            if (Grid.Cells[c] != CellType.Empty || Grid.Original[c] != CellType.Tree) continue;
            Grid.PlaceResource(c, CellType.Tree, ResourceAmountByType[(int)CellType.Tree]);
            Grid.Version++;
            return;
        }
    }
}
