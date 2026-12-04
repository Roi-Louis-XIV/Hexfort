using System.Collections.Generic;

namespace Hexfort.Sim;

/// <summary>
/// Vagues tirées des données : composition selon le poids de chaque ennemi déjà apparu, boss toutes les N vagues,
/// vagues organisées par rangs (béliers et trolls devant, archers derrière, chefs à la fin), jamais le même côté deux fois de suite.
/// </summary>
public sealed partial class Simulation
{
    private readonly List<int> _waveKinds = new List<int>();

    private void StartWave()
    {
        Wave++;
        long total = 30;
        for (int w = 1; w < Wave; w++) total = total * 107 / 100;
        total = total * WaveScalePercent / 100;
        if (total < 1) total = 1;

        int sideCount = Wave >= 3 ? 1 + _rng.Range(0, 3) : 1;
        int first = _rng.Range(0, 4);
        if (first == _lastFirstSide) first = (first + 1) % 4;
        _lastFirstSide = first;

        var sides = new int[sideCount];
        var anchors = new int[sideCount];
        string names = "";
        for (int s = 0; s < sideCount; s++)
        {
            sides[s] = (first + s) % 4;
            anchors[s] = _rng.Range(40 * Grid.CellMm, MapMm - 40 * Grid.CellMm);
            names += (s > 0 ? ", " : "") + SideNames[sides[s]];
        }

        // Ennemis possibles à cette vague, avec leur poids.
        _waveKinds.Clear();
        int totalWeight = 0;
        for (int k = 0; k < UnitDefs.Count; k++)
        {
            UnitDef d = UnitDefs.All[k];
            if (d.Team != Teams.Horde || d.WaveWeight <= 0 || d.FirstWave > Wave) continue;
            _waveKinds.Add(k);
            totalWeight += d.WaveWeight;
        }
        bool organized = Data != null && Wave >= Data.OrganizedWaveFrom;
        int rankDelay = Data != null ? Data.RankDelayTicks : 0;

        for (long k = 0; k < total; k++)
        {
            int kind = (int)UnitKind.Goblin;
            if (totalWeight > 0)
            {
                int r = _rng.Range(0, totalWeight);
                foreach (int candidate in _waveKinds)
                {
                    r -= UnitDefs.All[candidate].WaveWeight;
                    if (r < 0) { kind = candidate; break; }
                }
            }
            else
            {
                // Sans données : l'ancien mélange du prototype.
                int r = _rng.Range(0, 1000);
                kind = (int)(Wave >= 8 && r < 15 ? UnitKind.Troll : (Wave >= 4 && r < 265 ? UnitKind.Orc : UnitKind.Goblin));
            }
            int s = (int)(k % sideCount);
            EdgePosition(sides[s], anchors[s], 40 * Grid.CellMm, out int x, out int y);
            int delay = (int)(k * WaveSpawnSpreadTicks / total);
            if (organized) delay += UnitDefs.All[kind].WaveRank * rankDelay;
            _pending.Add(new PendingSpawn { Tick = Tick + delay, Kind = (UnitKind)kind, X = x, Y = y });
        }

        // Boss : toutes les N vagues, un de plus à chaque fois, sur le premier côté.
        if (Data != null && Data.BossKind >= 0 && Wave % Data.BossEvery == 0)
        {
            int bosses = Wave / Data.BossEvery;
            for (int b = 0; b < bosses; b++)
            {
                EdgePosition(sides[0], anchors[0], 10 * Grid.CellMm, out int x, out int y);
                _pending.Add(new PendingSpawn { Tick = Tick + WaveSpawnSpreadTicks + 3 * rankDelay, Kind = (UnitKind)Data.BossKind, X = x, Y = y });
            }
            Event("evt_boss", UnitDefs.All[Data.BossKind].Name);
        }

        LastWaveSize = (int)total;
        LastWaveSides = names;
        NextWaveTick = Tick + WaveIntervalTicks;
    }
}
