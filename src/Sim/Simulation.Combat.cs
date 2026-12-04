using System.Collections.Generic;

namespace Hexfort.Sim;

/// <summary>
/// Combat et déplacement de chaque unité : bonus contre certaines cibles, charge, auras, soins, feu, dégâts de zone,
/// portée minimale, régénération, pièges, postures, attaque en mouvement, formations, unités postées dans les tours.
/// </summary>
public sealed partial class Simulation
{
    public const byte StanceAggressive = 0, StanceDefensive = 1, StanceHold = 2;

    private readonly int[] _maxHp = new int[MaxUnits];
    private readonly int[] _bonusPct = new int[MaxUnits];   // horde : bonus de vague (PV et dégâts)
    private readonly int[] _moved = new int[MaxUnits];      // distance parcourue depuis le dernier coup (charge)
    private readonly int[] _burnTicks = new int[MaxUnits];
    private readonly int[] _burnDps = new int[MaxUnits];
    private readonly int[] _stun = new int[MaxUnits];
    public readonly byte[] Stance = new byte[MaxUnits];
    private readonly bool[] _hasSlot = new bool[MaxUnits];  // place à rejoindre en ligne droite (formation, point de ralliement)
    private readonly int[] _slotX = new int[MaxUnits];
    private readonly int[] _slotY = new int[MaxUnits];
    private readonly int[] _post = new int[MaxUnits];       // tour visée (index de bâtiment) ou -1
    public readonly bool[] Posted = new bool[MaxUnits];     // dans la tour
    private readonly List<int> _auraUnits = new List<int>();
    private readonly List<int> _scratch = new List<int>();

    public int MaxHpOf(int i) => _maxHp[i];

    private void ResetCombatState(int i)
    {
        _moved[i] = 0; _burnTicks[i] = 0; _burnDps[i] = 0; _stun[i] = 0;
        Stance[i] = StanceAggressive; _hasSlot[i] = false; _post[i] = -1; Posted[i] = false;
    }

    /// <summary>Liste des porteurs d'aura, refaite à chaque tick (ils sont peu nombreux).</summary>
    private void BuildAuraList()
    {
        _auraUnits.Clear();
        for (int i = 0; i < HighWater; i++)
            if (Alive[i] && Hp[i] > 0 && UnitDefs.All[Kind[i]].AuraPercent > 0) _auraUnits.Add(i);
    }

    // ------------------------------------------------------------------ Mise à jour d'une unité

    private void UpdateUnit(int i)
    {
        int kind = Kind[i];
        UnitDef def = UnitDefs.All[kind];
        if (Cooldown[i] > 0) Cooldown[i]--;
        int team = def.Team;
        int cell = Grid.CellIndexAtMm(X[i], Y[i]);

        // Effets dans la durée : brûlure, régénération, soins.
        if (_burnTicks[i] > 0)
        {
            _burnTicks[i]--;
            if (_burnTicks[i] % TicksPerSecond == 0) Hp[i] -= _burnDps[i];
        }
        if ((i + Tick) % TicksPerSecond == 0)
        {
            if (def.RegenPercentPerSecond > 0 && Hp[i] < _maxHp[i])
                Hp[i] = System.Math.Min(_maxHp[i], Hp[i] + System.Math.Max(1, _maxHp[i] * def.RegenPercentPerSecond / 100));
            if (def.HealPerSecond > 0) HealAround(i, def);
        }
        if (team == Teams.Horde)
        {
            CellEffectsOnHorde(i, cell);
            if (Hp[i] <= 0) return;
        }
        if (_stun[i] > 0) { _stun[i]--; return; }

        // 0. Paysans : fuite, chantiers, récolte, fermes.
        if (Kind[i] == (byte)UnitKind.Peasant)
        {
            if (((i + Tick) & 3) == 0 && FindTarget(i, team, Data != null ? Data.FleeRangeMm : 12000) >= 0)
                _fleeTicks[i] = Data != null ? Data.FleeTicks : 120;
            if (_fleeTicks[i] > 0)
            {
                _fleeTicks[i]--;
                if (_coreField.Dist[cell] > 14)
                {
                    int toCore = _coreField.Next[cell];
                    if (toCore >= 0) MoveToward(i, def, Grid.CenterMmX(toCore), Grid.CenterMmY(toCore));
                    else MoveToward(i, def, CoreCenterXMm, CoreCenterYMm);
                }
                Separate(i, def);
                return;
            }
        }
        switch (WorkState[i])
        {
            case WorkConstruct: UpdateBuilder(i, def, cell); Separate(i, def); return;
            case WorkFortSite: UpdateSiteWorker(i, def, cell); Separate(i, def); return;
            case WorkFarm: UpdateFarmer(i, def, cell); Separate(i, def); return;
            case WorkIdle: break;
            default: UpdatePeasantWork(i, def, cell); Separate(i, def); return;
        }

        // Unité envoyée dans une tour.
        if (_post[i] >= 0 && UpdatePosted(i, def, cell)) return;

        // 1. Combat : attaquer l'ennemi le plus proche à portée.
        bool attackMove = Order[i] != 0 && _ordersById.TryGetValue(Order[i], out OrderInfo current) && current.AttackMove;
        if (!def.StructuresOnly && def.Damage > 0)
        {
            int range = RangeOf(i, def, cell);
            // La cible précédente est revalidée à chaque tick (peu coûteux) ; une nouvelle recherche
            // n'a lieu qu'un tick sur quatre par unité, en décalé, pour tenir des dizaines de milliers d'unités.
            int target = -1;
            int cached = _target[i];
            if (cached >= 0 && IsAliveTarget(cached, _targetGen[i]) && InReach(i, cached, range, def) && !TooClose(i, cached, def)) target = cached;
            else if (((i + Tick) & 3) == 0)
            {
                target = def.MinRangeMm > 0 ? FindTargetBeyond(i, team, range, def.MinRangeMm) : FindTarget(i, team, range);
                _target[i] = target;
                _targetGen[i] = target >= 0 ? Generation[target] : 0;
            }
            if (target >= 0)
            {
                if (Cooldown[i] == 0)
                {
                    Strike(i, target, def);
                    Cooldown[i] = def.CooldownTicks;
                    if (def.Ranged && Shots.Count < 3000)
                        Shots.Add(new Shot { FromX = X[i], FromY = Y[i], ToX = X[target], ToY = Y[target] });
                }
                // On reste sur place pour se battre, sauf une unité du joueur en simple déplacement.
                if (team == Teams.Horde || Order[i] == 0 || attackMove)
                {
                    Separate(i, def);
                    return;
                }
            }
        }

        // 2. Déplacement.
        bool hasDest = false;
        int destX = 0, destY = 0;
        if (team == Teams.Horde)
        {
            int next = _hordeField.Next[cell];
            if (next < 0)
            {
                destX = CoreCenterXMm; destY = CoreCenterYMm; hasDest = true;
            }
            else
            {
                if (Grid.IsHordeObstacle(Grid.Cells[next]))
                {
                    long dx = Grid.CenterMmX(next) - X[i];
                    long dy = Grid.CenterMmY(next) - Y[i];
                    long reach = 500 + def.RadiusMm + def.RangeMm;
                    if (dx * dx + dy * dy <= reach * reach)
                    {
                        if (Cooldown[i] == 0)
                        {
                            AttackStructure(next, i, def);
                            Cooldown[i] = def.CooldownTicks;
                        }
                        Separate(i, def);
                        return;
                    }
                }
                destX = Grid.CenterMmX(next); destY = Grid.CenterMmY(next); hasDest = true;
            }
        }
        else
        {
            if (Order[i] != 0 && _ordersById.TryGetValue(Order[i], out OrderInfo order))
            {
                int dist = order.Field.Dist[cell];
                int next = order.Field.Next[cell];
                if (dist <= order.ArrivalCost || next < 0) Order[i] = 0;
                else { destX = Grid.CenterMmX(next); destY = Grid.CenterMmY(next); hasDest = true; }
                // En attaque, l'infanterie fonce sur les ennemis proches rencontrés en chemin.
                if (attackMove && !def.Ranged && ((i + Tick) & 7) == 0)
                {
                    int foe = FindTarget(i, team, AggroRangeMm);
                    if (foe >= 0) { destX = X[foe]; destY = Y[foe]; hasDest = true; }
                }
            }
            if (!hasDest)
            {
                Order[i] = 0;
                if (_hasSlot[i])
                {
                    // Place dans la formation, ou point de ralliement : on y va en ligne droite.
                    long dx = _slotX[i] - X[i], dy = _slotY[i] - Y[i];
                    if (dx * dx + dy * dy <= 300L * 300L) _hasSlot[i] = false;
                    else { destX = _slotX[i]; destY = _slotY[i]; hasDest = true; }
                }
                else if (!def.Ranged && !def.Builder && Stance[i] != StanceHold)
                {
                    // Posture agressive : l'infanterie au repos va au-devant des ennemis proches ;
                    // posture défensive : seulement les tout proches.
                    int aggro = Stance[i] == StanceDefensive ? AggroRangeMm / 2 : AggroRangeMm;
                    int foe = _chase[i];
                    if (foe < 0 || !IsAliveTarget(foe, _chaseGen[i]))
                    {
                        foe = -1;
                        if (((i + Tick) & 7) == 0)
                        {
                            foe = FindTarget(i, team, aggro);
                            _chase[i] = foe;
                            _chaseGen[i] = foe >= 0 ? Generation[foe] : 0;
                        }
                    }
                    if (foe >= 0) { destX = X[foe]; destY = Y[foe]; hasDest = true; }
                }
            }
        }

        if (hasDest) MoveToward(i, def, destX, destY);
        Separate(i, def);
    }

    // ------------------------------------------------------------------ Portée et cibles

    private int RangeOf(int i, UnitDef def, int cell)
    {
        int range = def.RangeMm;
        if (def.Team == Teams.Player && ModRange.Length > Kind[i]) range = range * (100 + ModRange[Kind[i]]) / 100;
        if (def.Ranged && (Grid.Cells[cell] == CellType.Wall || Grid.Height[cell] > 0 || Posted[i]))
        {
            int bonus = Data != null ? Data.HeightBonusMm : HeightRangeBonusMm;
            if (def.Team == Teams.Player) bonus = bonus * (100 + ModWallRange) / 100;
            range += bonus;
        }
        return range;
    }

    private bool TooClose(int i, int j, UnitDef def)
    {
        if (def.MinRangeMm <= 0) return false;
        long dx = X[j] - X[i], dy = Y[j] - Y[i];
        return dx * dx + dy * dy < (long)def.MinRangeMm * def.MinRangeMm;
    }

    /// <summary>Comme FindTarget, mais en ignorant les ennemis trop proches (engins à portée minimale).</summary>
    private int FindTargetBeyond(int i, int team, int rangeMm, int minMm)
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
        long min2 = (long)minMm * minMm;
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
                long dx = X[j] - X[i], dy = Y[j] - Y[i];
                long d2 = dx * dx + dy * dy;
                long reach = rangeMm + def.RadiusMm + dj.RadiusMm;
                if (d2 >= min2 && d2 <= reach * reach && d2 < bestD2) { bestD2 = d2; best = j; }
                if (++scanned > 512) return best;
            }
        }
        return best;
    }

    /// <summary>Remplit _scratch avec les unités vivantes à moins de radiusMm du point (x, y).</summary>
    private void CollectInRadius(int x, int y, int radiusMm)
    {
        _scratch.Clear();
        int bx0 = SimMath.Clamp((x - radiusMm) / BucketMm, 0, _bucketsW - 1);
        int bx1 = SimMath.Clamp((x + radiusMm) / BucketMm, 0, _bucketsW - 1);
        int by0 = SimMath.Clamp((y - radiusMm) / BucketMm, 0, _bucketsH - 1);
        int by1 = SimMath.Clamp((y + radiusMm) / BucketMm, 0, _bucketsH - 1);
        long r2 = (long)radiusMm * radiusMm;
        for (int by = by0; by <= by1; by++)
        for (int bx = bx0; bx <= bx1; bx++)
        {
            int b = by * _bucketsW + bx;
            for (int s = _bucketStart[b]; s < _bucketStart[b + 1]; s++)
            {
                int j = _bucketItems[s];
                if (!Alive[j] || Hp[j] <= 0) continue;
                long dx = X[j] - x, dy = Y[j] - y;
                if (dx * dx + dy * dy <= r2) _scratch.Add(j);
            }
        }
    }

    // ------------------------------------------------------------------ Dégâts

    private void Strike(int i, int target, UnitDef def)
    {
        Hit(i, target, def, true);
        if (def.ZoneMm > 0)
        {
            // Dégâts de zone autour de la cible (engins de siège, éléphants, boss).
            int tx = X[target], ty = Y[target];
            CollectInRadius(tx, ty, def.ZoneMm);
            for (int k = 0; k < _scratch.Count; k++)
            {
                int j = _scratch[k];
                if (j == target || UnitDefs.All[Kind[j]].Team == def.Team) continue;
                Hit(i, j, def, false);
            }
        }
        _moved[i] = 0;
    }

    private void Hit(int i, int t, UnitDef def, bool primary)
    {
        UnitDef td = UnitDefs.All[Kind[t]];
        if (def.FireDamage && td.FireImmune) return;
        long dmg = def.Damage;
        if (Data != null) dmg = dmg * Data.Bonus(Kind[i], Kind[t]) / 100;
        if (def.Team == Teams.Player) { if (ModDamage.Length > Kind[i]) dmg = dmg * (100 + ModDamage[Kind[i]]) / 100; }
        else dmg = dmg * (100 + _bonusPct[i]) / 100;
        int aura = AuraFor(i, def.Team);
        if (aura > 0) dmg = dmg * (100 + aura) / 100;
        int chargeDistance = Data != null ? Data.ChargeDistanceMm : 5000;
        if (primary && def.ChargePercent > 0 && _moved[i] >= chargeDistance)
        {
            int charge = def.ChargePercent + (def.Team == Teams.Player && ModCharge.Length > Kind[i] ? ModCharge[Kind[i]] : 0);
            dmg = dmg * charge / 100;
        }
        if (def.FireDamage) dmg = dmg * td.FireWeaknessPercent / 100;

        // Armure : chaque point retire un pourcentage, plafonné ; certaines armes en ignorent une partie.
        int armor = def.Ranged ? td.ArmorRanged : td.ArmorMelee;
        long reduction = (long)armor * (Data != null ? Data.ArmorPercentPerPoint : 8);
        if (td.Team == Teams.Player && ModArmor.Length > Kind[t]) reduction = reduction * (100 + ModArmor[Kind[t]]) / 100;
        reduction = reduction * (100 - def.IgnoreArmorPercent) / 100;
        reduction = SimMath.Clamp((int)reduction, 0, Data != null ? Data.ArmorMaxPercent : 80);
        dmg = dmg * (100 - reduction) / 100;
        Hp[t] -= (int)System.Math.Max(1L, dmg);

        if (def.BurnPerSecond > 0 && !td.FireImmune)
        {
            _burnTicks[t] = def.BurnTicks;
            _burnDps[t] = def.BurnPerSecond * td.FireWeaknessPercent / 100;
        }
    }

    /// <summary>Meilleure aura alliée qui couvre l'unité (les auras ne se cumulent pas).</summary>
    private int AuraFor(int i, int team)
    {
        int best = 0;
        for (int k = 0; k < _auraUnits.Count; k++)
        {
            int a = _auraUnits[k];
            UnitDef ad = UnitDefs.All[Kind[a]];
            if (ad.Team != team || ad.AuraPercent <= best) continue;
            long dx = X[a] - X[i], dy = Y[a] - Y[i];
            if (dx * dx + dy * dy <= (long)ad.AuraRadiusMm * ad.AuraRadiusMm) best = ad.AuraPercent;
        }
        return best;
    }

    private void HealAround(int i, UnitDef def)
    {
        CollectInRadius(X[i], Y[i], def.HealRadiusMm);
        for (int k = 0; k < _scratch.Count; k++)
        {
            int j = _scratch[k];
            if (UnitDefs.All[Kind[j]].Team != def.Team || Hp[j] >= _maxHp[j]) continue;
            Hp[j] = System.Math.Min(_maxHp[j], Hp[j] + def.HealPerSecond);
        }
    }

    private void AttackStructure(int cell, int i, UnitDef def)
    {
        int damage = def.Damage * def.StructureDamageMult * (100 + _bonusPct[i]) / 100;
        CellType t = Grid.Cells[cell];
        if (t == CellType.Core)
        {
            CoreHp -= damage;
            if (CoreHp <= 0) { CoreHp = 0; GameOver = true; }
        }
        else if (t == CellType.Wall || t == CellType.Gate)
        {
            Grid.StructureHp[cell] -= damage;
            if (Grid.StructureHp[cell] <= 0) Grid.DestroyWall(cell);
        }
        else if (t == CellType.Building)
        {
            DamageBuilding(Grid.BuildingAt[cell], damage);
        }
    }

    /// <summary>Pièges et pieux sous un ennemi.</summary>
    private void CellEffectsOnHorde(int i, int cell)
    {
        CellType t = Grid.Cells[cell];
        if (Data == null || (t != CellType.Trap && t != CellType.Stakes) || Grid.Fort[cell] < 0) return;
        FortType ft = Data.Forts[Grid.Fort[cell]];
        if (t == CellType.Trap)
        {
            if (ft.TrapZoneMm > 0)
            {
                CollectInRadius(Grid.CenterMmX(cell), Grid.CenterMmY(cell), ft.TrapZoneMm);
                for (int k = 0; k < _scratch.Count; k++)
                    if (UnitDefs.All[Kind[_scratch[k]]].Team == Teams.Horde) Hp[_scratch[k]] -= ft.TrapDamage;
            }
            else
            {
                Hp[i] -= ft.TrapDamage;
                _stun[i] = ft.TrapStunTicks;
            }
            Grid.Cells[cell] = CellType.Empty;
            Grid.Fort[cell] = -1;
            Grid.Version++;
        }
        else if ((i + Tick) % TicksPerSecond == 0)
        {
            Hp[i] -= ft.ContactDamagePerSecond;
            Grid.StructureHp[cell] -= ft.ContactDamagePerSecond;
            if (Grid.StructureHp[cell] <= 0) Grid.DestroyWall(cell);
        }
    }

    // ------------------------------------------------------------------ Déplacement

    private void MoveToward(int i, UnitDef def, int destX, int destY)
    {
        long vx = destX - X[i];
        long vy = destY - Y[i];
        long d = SimMath.ISqrt(vx * vx + vy * vy);
        if (d == 0) return;
        int step = def.SpeedMmPerTick;
        if (def.Team == Teams.Player && ModSpeed.Length > Kind[i]) step = step * (100 + ModSpeed[Kind[i]]) / 100;
        int cell = Grid.CellIndexAtMm(X[i], Y[i]);
        CellType here = Grid.Cells[cell];
        if (Data != null && !(here == CellType.Drawbridge && Grid.Open[cell]))
            step = step * Data.CellSpeedPercent[(int)here] / 100;
        if (step <= 0) return;
        int nx, ny;
        if (d <= step) { nx = destX; ny = destY; }
        else
        {
            nx = X[i] + (int)(vx * step / d);
            ny = Y[i] + (int)(vy * step / d);
        }
        TryMoveTo(i, def, nx, ny);
    }

    private bool IsBlocked(int team, int c)
    {
        CellType t = Grid.Cells[c];
        if (Grid.IsSolid(t) || t == CellType.Building) return true;
        if (team == Teams.Horde) return t == CellType.Wall || t == CellType.Core || t == CellType.Gate;
        if (t == CellType.Gate || t == CellType.Drawbridge) return !Grid.Open[c];
        if (t == CellType.Moat) return true;
        if (t == CellType.Site) return Grid.SiteUnder[c] == CellType.Water || Grid.SiteUnder[c] == CellType.Moat;
        return false;
    }

    private void TryMoveTo(int i, UnitDef def, int nx, int ny)
    {
        nx = SimMath.Clamp(nx, 0, MapMm - 1);
        ny = SimMath.Clamp(ny, 0, MapMm - 1);
        int ox = X[i], oy = Y[i];
        // Une unité coincée dans un obstacle (bâtiment posé sur elle…) peut toujours en sortir.
        bool stuck = IsBlocked(def.Team, Grid.CellIndexAtMm(X[i], Y[i]));
        if (stuck || !IsBlocked(def.Team, Grid.CellIndexAtMm(nx, ny))) { X[i] = nx; Y[i] = ny; }
        // Sinon glisser le long de l'obstacle, un axe à la fois.
        else if (!IsBlocked(def.Team, Grid.CellIndexAtMm(nx, Y[i]))) X[i] = nx;
        else if (!IsBlocked(def.Team, Grid.CellIndexAtMm(X[i], ny))) Y[i] = ny;
        _moved[i] += SimMath.Abs(X[i] - ox) + SimMath.Abs(Y[i] - oy);
    }

    // ------------------------------------------------------------------ Tours

    /// <summary>Unité envoyée dans une tour : elle y va, s'y poste si une place est libre, puis tire de là-haut.</summary>
    private bool UpdatePosted(int i, UnitDef def, int cell)
    {
        int index = _post[i];
        Building b = index < Buildings.Count ? Buildings[index] : null;
        if (b == null || !b.Alive || !b.Built) { Unpost(i); return false; }
        if (!Posted[i])
        {
            int left = b.CellX * Grid.CellMm, top = b.CellY * Grid.CellMm;
            int right = left + b.Size * Grid.CellMm, bottom = top + b.Size * Grid.CellMm;
            int dx = X[i] < left ? left - X[i] : (X[i] > right ? X[i] - right : 0);
            int dy = Y[i] < top ? top - Y[i] : (Y[i] > bottom ? Y[i] - bottom : 0);
            if (dx > 1500 || dy > 1500)
            {
                int next = BuildingField(index, b).Next[cell];
                if (next >= 0) MoveToward(i, def, Grid.CenterMmX(next), Grid.CenterMmY(next));
                Separate(i, def);
                return true;
            }
            if (b.Occupants >= Data.Buildings[b.Type].PostSlots) { Unpost(i); return false; }
            b.Occupants++;
            Posted[i] = true;
            X[i] = left + b.Size * Grid.CellMm / 2 + (b.Occupants % 3 - 1) * 400;
            Y[i] = top + b.Size * Grid.CellMm / 2 + (b.Occupants / 3 - 1) * 400;
            PrevX[i] = X[i]; PrevY[i] = Y[i];
        }
        // Posté : il tire sans bouger (avec le bonus de hauteur), à l'abri du corps à corps.
        if (def.Damage > 0 && Cooldown[i] == 0)
        {
            int range = RangeOf(i, def, cell);
            int target = FindTarget(i, def.Team, range);
            if (target >= 0)
            {
                Strike(i, target, def);
                Cooldown[i] = def.CooldownTicks;
                if (def.Ranged && Shots.Count < 3000) Shots.Add(new Shot { FromX = X[i], FromY = Y[i], ToX = X[target], ToY = Y[target] });
            }
        }
        return true;
    }

    private void Unpost(int i)
    {
        if (Posted[i] && _post[i] >= 0 && _post[i] < Buildings.Count) Buildings[_post[i]].Occupants--;
        Posted[i] = false;
        _post[i] = -1;
    }

    // ------------------------------------------------------------------ Ordres de contrôle

    private void ApplyStance(SetStanceCommand cmd)
    {
        for (int k = 0; k < cmd.Units.Length; k++)
            if (IsValidPlayerUnit(cmd.Units[k], cmd.Generations[k])) Stance[cmd.Units[k]] = (byte)SimMath.Clamp(cmd.Stance, 0, 2);
    }

    private void ApplyGarrison(GarrisonCommand cmd)
    {
        if (cmd.Building < 0 || cmd.Building >= Buildings.Count) return;
        Building b = Buildings[cmd.Building];
        if (!b.Alive || !b.Built || Data.Buildings[b.Type].PostSlots <= 0) return;
        for (int k = 0; k < cmd.Units.Length; k++)
        {
            int i = cmd.Units[k];
            if (!IsValidPlayerUnit(i, cmd.Generations[k]) || UnitDefs.All[Kind[i]].Builder) continue;
            Unpost(i);
            _post[i] = cmd.Building;
            Order[i] = 0;
            _hasSlot[i] = false;
        }
    }

    private void ApplyRally(SetRallyCommand cmd)
    {
        if (cmd.Building < 0 || cmd.Building >= Buildings.Count) return;
        Building b = Buildings[cmd.Building];
        b.HasRally = true;
        b.RallyX = SimMath.Clamp(cmd.XMm, 0, MapMm - 1);
        b.RallyY = SimMath.Clamp(cmd.YMm, 0, MapMm - 1);
    }

    /// <summary>
    /// Places de formation : ligne (large), colonne (étroite) ou carré, tournées face à la direction de marche.
    /// Chaque unité rejoint sa place en ligne droite une fois arrivée.
    /// </summary>
    private void AssignFormation(MoveCommand move, int valid)
    {
        long sx = 0, sy = 0;
        for (int k = 0; k < move.Units.Length; k++)
        {
            int i = move.Units[k];
            if (!IsValidPlayerUnit(i, move.Generations[k])) continue;
            sx += X[i]; sy += Y[i];
        }
        long cx = sx / valid, cy = sy / valid;
        long dirX = move.TargetXMm - cx, dirY = move.TargetYMm - cy;
        long d = SimMath.ISqrt(dirX * dirX + dirY * dirY);
        if (d == 0) { dirX = 0; dirY = 1000; d = 1000; }
        int root = (int)SimMath.ISqrt(valid);
        int cols = move.Formation == 1 ? root * 3 : (move.Formation == 2 ? root / 3 : root);
        cols = SimMath.Clamp(cols, 1, valid);
        int spacing = Data != null ? Data.FormationSpacingMm : 1200;
        int n = 0;
        for (int k = 0; k < move.Units.Length; k++)
        {
            int i = move.Units[k];
            if (!IsValidPlayerUnit(i, move.Generations[k])) continue;
            long side = (long)(n % cols - (cols - 1) / 2) * spacing;
            long back = -(long)(n / cols) * spacing;
            _slotX[i] = SimMath.Clamp((int)(move.TargetXMm + (side * -dirY + back * dirX) / d), 0, MapMm - 1);
            _slotY[i] = SimMath.Clamp((int)(move.TargetYMm + (side * dirX + back * dirY) / d), 0, MapMm - 1);
            _hasSlot[i] = true;
            n++;
        }
    }
}
