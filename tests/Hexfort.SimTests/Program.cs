using System;
using System.Diagnostics;
using Hexfort.Sim;

namespace Hexfort.SimTests;

/// <summary>
/// Tests de la simulation, lancés en console (sans Godot) :
///   dotnet run --project tests/Hexfort.SimTests -c Release
/// Code de sortie 0 si tout passe, 1 sinon.
/// </summary>
public static class Program
{
    private static int _failures;
    private static GameData _data;

    public static int Main(string[] args)
    {
        Console.WriteLine("=== Tests de la simulation Hexfort ===");

        string dir = GameData.FindDataDirectory();
        Check(dir != null, "dossier data/ trouvé");
        if (dir == null) return 1;
        _data = GameData.Load(dir);
        Check(_data.Units.Length == 58 && _data.Techs.Count >= 205 && _data.Buildings.Count > 20,
            $"données chargées : {_data.Units.Length} unités, {_data.Techs.Count} recherches, {_data.Buildings.Count} bâtiments");

        TestIntegerSqrt();
        TestDeterminism();
        TestDifferentSeedsDiffer();
        TestWavesArrive();
        TestEconomy();
        TestKingdom();
        TestFortificationsAndTechs();
        {
            Console.WriteLine("\nCarte carrée de taille variable");
            var big = new Simulation(3, _data, 512);
            for (int t = 0; t < 200; t++) big.Step();
            Check(big.MapSize == 512 && big.Grid.Width == 512, $"partie sur une carte de 512 × 512 ({big.MapSize})");
        }
        Benchmark(50000, 200);

        Console.WriteLine(_failures == 0 ? "\nTOUS LES TESTS PASSENT" : $"\n{_failures} TEST(S) EN ÉCHEC");
        return _failures == 0 ? 0 : 1;
    }

    private static void Check(bool condition, string name)
    {
        Console.WriteLine($"  [{(condition ? "OK" : "ÉCHEC")}] {name}");
        if (!condition) _failures++;
    }

    private static void TestIntegerSqrt()
    {
        Console.WriteLine("\nRacine carrée entière");
        bool ok = true;
        for (long v = 0; v < 200000; v++)
        {
            long r = SimMath.ISqrt(v);
            if (r * r > v || (r + 1) * (r + 1) <= v) { ok = false; break; }
        }
        long big = 65_000_000_000L;
        long rb = SimMath.ISqrt(big);
        ok &= rb * rb <= big && (rb + 1) * (rb + 1) > big;
        Check(ok, "ISqrt exacte sur 0..200 000 et sur une grande valeur");
    }

    /// <summary>Script d'ordres identique pour deux simulations : sélection, déplacement, murs, vagues.</summary>
    private static void ApplyScript(Simulation sim)
    {
        switch (sim.Tick)
        {
            case 5:
                sim.Enqueue(new SetWaveScaleCommand { Percent = 400 });
                sim.Enqueue(new NextWaveCommand());
                break;
            case 40:
                sim.Enqueue(new BuildWallsCommand { Cells = new[] { sim.Grid.Index(100, 100), sim.Grid.Index(101, 100), sim.Grid.Index(102, 100) } });
                break;
            case 60:
            {
                var units = new System.Collections.Generic.List<int>();
                var gens = new System.Collections.Generic.List<int>();
                for (int i = 0; i < sim.HighWater && units.Count < 50; i++)
                {
                    if (sim.IsValidPlayerUnit(i, sim.Generation[i])) { units.Add(i); gens.Add(sim.Generation[i]); }
                }
                sim.Enqueue(new MoveCommand { Units = units.ToArray(), Generations = gens.ToArray(), TargetXMm = 140000, TargetYMm = 120000 });
                break;
            }
            case 300:
                sim.Enqueue(new NextWaveCommand());
                break;
        }
    }

    private static void TestDeterminism()
    {
        Console.WriteLine("\nDéterminisme (lockstep)");
        var a = new Simulation(12345, _data);
        var b = new Simulation(12345, _data);
        bool same = true;
        int firstDiff = -1;
        for (int t = 0; t < 1200; t++)
        {
            ApplyScript(a);
            ApplyScript(b);
            a.Step();
            b.Step();
            if (a.Tick % 10 == 0 && a.StateHash != b.StateHash)
            {
                same = false;
                firstDiff = a.Tick;
                break;
            }
        }
        Check(same, same
            ? $"deux simulations identiques sur 1 200 ticks (empreinte {a.StateHash:X16}, {a.HordeCount} ennemis)"
            : $"divergence au tick {firstDiff}");
    }

    private static void TestDifferentSeedsDiffer()
    {
        Console.WriteLine("\nGraines différentes");
        var a = new Simulation(1, _data);
        var b = new Simulation(2, _data);
        for (int t = 0; t < 100; t++) { a.Step(); b.Step(); }
        Check(a.StateHash != b.StateHash, "deux graines différentes donnent deux parties différentes");
    }

    private static void TestWavesArrive()
    {
        Console.WriteLine("\nVagues");
        var sim = new Simulation(7, _data);
        sim.Enqueue(new NextWaveCommand());
        for (int t = 0; t < 200; t++) sim.Step();
        Check(sim.Wave == 1, "la vague 1 démarre sur commande");
        Check(sim.HordeCount > 0, $"des ennemis sont apparus ({sim.HordeCount})");

        long killsBefore = sim.Kills;
        for (int t = 0; t < 2400; t++) sim.Step();
        Check(sim.Kills > killsBefore, $"les défenseurs tuent des ennemis ({sim.Kills} tués)");
        Check(sim.ResearchPoints > 0, $"les ennemis tués rapportent des points de recherche ({sim.ResearchPoints})");
    }

    private static void TestEconomy()
    {
        Console.WriteLine("\nÉconomie");
        var sim = new Simulation(99, _data);

        // Envoie tous les paysans sur l'arbre le plus proche du centre-ville.
        int tree = -1;
        int bestDist = int.MaxValue;
        for (int i = 0; i < sim.Grid.Cells.Length; i++)
        {
            if (sim.Grid.Cells[i] != CellType.Tree) continue;
            int dx = sim.Grid.CenterMmX(i) - sim.CoreCenterXMm;
            int dy = sim.Grid.CenterMmY(i) - sim.CoreCenterYMm;
            int d = Math.Abs(dx) + Math.Abs(dy);
            if (d < bestDist) { bestDist = d; tree = i; }
        }
        Check(tree >= 0, "il y a des arbres sur la carte");
        if (tree < 0) return;

        var units = new System.Collections.Generic.List<int>();
        var gens = new System.Collections.Generic.List<int>();
        for (int i = 0; i < sim.HighWater; i++)
        {
            if (sim.Alive[i] && sim.Kind[i] == (byte)UnitKind.Peasant) { units.Add(i); gens.Add(sim.Generation[i]); }
        }
        Check(units.Count == 20, $"20 paysans au départ ({units.Count})");

        long woodBefore = sim.Resources[(int)ResourceKind.Wood];
        sim.Enqueue(new HarvestCommand { Units = units.ToArray(), Generations = gens.ToArray(), Cell = tree });
        for (int t = 0; t < 1200; t++) sim.Step(); // une minute
        long woodAfter = sim.Resources[(int)ResourceKind.Wood];
        Check(woodAfter > woodBefore, $"les paysans rapportent du bois ({woodBefore} -> {woodAfter})");

        long foodBefore = sim.Resources[(int)ResourceKind.Food];
        int peasantsBefore = CountKind(sim, UnitKind.Peasant);
        sim.Enqueue(new SpawnUnitsCommand { Kind = UnitKind.Peasant, Count = 2 });
        sim.Step();
        Check(CountKind(sim, UnitKind.Peasant) == peasantsBefore + 2 && sim.Resources[(int)ResourceKind.Food] == foodBefore - 100,
            "acheter 2 paysans coûte 100 de nourriture");
    }

    private static void TestKingdom()
    {
        Console.WriteLine("\nBâtiments, chantiers, production, recherche, âges");
        var sim = new Simulation(5, _data);
        int caserne = _data.BuildingIndexOf("caserne");
        int maison = _data.BuildingIndexOf("maison");
        int cx = sim.CoreCenterXMm / 1000 + 6, cy = sim.CoreCenterYMm / 1000 - 2;

        var peasants = new System.Collections.Generic.List<int>();
        var gens = new System.Collections.Generic.List<int>();
        for (int i = 0; i < sim.HighWater; i++)
            if (sim.Alive[i] && sim.Kind[i] == (byte)UnitKind.Peasant && peasants.Count < 5) { peasants.Add(i); gens.Add(sim.Generation[i]); }

        sim.Enqueue(new AddResourcesCommand { Amount = 5000, ResearchPoints = 5000 });
        sim.Enqueue(new PlaceBuildingCommand { BuildingType = caserne, CellX = cx, CellY = cy, Builders = peasants.ToArray(), BuilderGenerations = gens.ToArray() });
        sim.Enqueue(new PlaceBuildingCommand { BuildingType = maison, CellX = cx, CellY = cy + 6 });
        sim.Step();
        Check(sim.Buildings.Count == 2, $"caserne (disponible dès le départ) et maison posées ({sim.Buildings.Count})");
        for (int t = 0; t < 20 * 90 && !sim.Buildings[0].Built; t++) sim.Step();
        Check(sim.Buildings[0].Built, "5 paysans construisent la caserne");
        Check(!sim.Buildings[1].Built, "la maison sans paysan ne se construit pas toute seule");

        int milicien = UnitDefs.IndexOf("milicien");
        int soldat = UnitDefs.IndexOf("homme_d_armes");
        sim.Enqueue(new TrainUnitsCommand { Building = 0, Kind = milicien, Count = 1 });
        sim.Step();
        Check(sim.Buildings[0].Queue.Count == 0, "le milicien demande sa recherche : la caserne ne forme que son unité de base");
        int before = CountKind(sim, UnitKind.ManAtArms);
        sim.Enqueue(new TrainUnitsCommand { Building = 0, Kind = soldat, Count = 3 });
        for (int t = 0; t < 20 * 50; t++) sim.Step();
        Check(CountKind(sim, UnitKind.ManAtArms) == before + 3, $"3 hommes d'armes formés l'un après l'autre ({CountKind(sim, UnitKind.ManAtArms) - before})");

        // Réparation : on abîme la caserne, les paysans la réparent contre des ressources.
        Building caserneB = sim.Buildings[0];
        caserneB.Hp = caserneB.MaxHp / 2;
        long woodBefore = sim.Resources[(int)ResourceKind.Wood];
        sim.Enqueue(new ConstructCommand { Units = peasants.ToArray(), Generations = gens.ToArray(), Building = 0 });
        for (int t = 0; t < 20 * 30; t++) sim.Step();
        Check(caserneB.Hp > caserneB.MaxHp / 2 && sim.Resources[(int)ResourceKind.Wood] < woodBefore,
            $"les paysans réparent la caserne ({caserneB.Hp} / {caserneB.MaxHp} PV, bois {woodBefore} -> {sim.Resources[(int)ResourceKind.Wood]})");

        int hpBefore = sim.Buildings[0].MaxHp;
        sim.Enqueue(new StartResearchCommand { Tech = _data.TechIndexOf("caserne_niveau_2") });
        sim.Step();
        Check(sim.ActiveTech < 0 || sim.Age < 3, "le niveau 2 de la caserne attend l'âge III");
        while (sim.ActiveTech >= 0) sim.Step();
        for (int a = 0; a < 2; a++)
        {
            sim.Enqueue(new AddResourcesCommand { Amount = 20000 });
            sim.Enqueue(new AdvanceAgeCommand());
            for (int t = 0; t < 20 * 400 && sim.AgeRemainingTicks >= 0; t++) { sim.Step(); if (sim.AgeRemainingTicks == 0) break; }
        }
        Check(sim.Age == 3, $"passage aux âges II puis III ({sim.Age})");
        sim.Enqueue(new StartResearchCommand { Tech = _data.TechIndexOf("caserne_niveau_2") });
        sim.Step();
        while (sim.ActiveTech >= 0) sim.Step();
        Check(sim.Buildings[0].Level == 2 && sim.Buildings[0].MaxHp > hpBefore,
            $"la recherche améliore la caserne existante ({hpBefore} -> {sim.Buildings[0].MaxHp} PV)");
        sim.Enqueue(new PlaceBuildingCommand { BuildingType = caserne, CellX = cx, CellY = cy - 6 });
        sim.Step();
        Check(sim.Buildings.Count == 3 && sim.Buildings[2].Level == 2, "une nouvelle caserne naît au niveau 2");
    }

    private static void TestFortificationsAndTechs()
    {
        Console.WriteLine("\nFortifications, portes, effets des technologies, bonus de combat");
        var sim = new Simulation(11, _data);
        sim.Enqueue(new AddResourcesCommand { Amount = 5000, ResearchPoints = 5000 });

        var peasants = new System.Collections.Generic.List<int>();
        var gens = new System.Collections.Generic.List<int>();
        for (int i = 0; i < sim.HighWater; i++)
            if (sim.Alive[i] && sim.Kind[i] == (byte)UnitKind.Peasant && peasants.Count < 6) { peasants.Add(i); gens.Add(sim.Generation[i]); }

        int palissade = _data.Forts.FindIndex(f => f.Id == "palissade");
        int cx = sim.CoreCenterXMm / 1000, cy = sim.CoreCenterYMm / 1000 + 8;
        var cells = new int[5];
        for (int k = 0; k < 5; k++) cells[k] = sim.Grid.Index(cx - 2 + k, cy);
        sim.Enqueue(new BuildFortCommand { FortType = palissade, Cells = cells, Builders = peasants.ToArray(), BuilderGenerations = gens.ToArray() });
        sim.Step();
        Check(sim.Grid.Cells[cells[0]] == CellType.Site, "la palissade commence en chantier");
        for (int t = 0; t < 20 * 60; t++) sim.Step();
        int built = 0;
        foreach (int c in cells) if (sim.Grid.Cells[c] == CellType.Wall) built++;
        Check(built == 5, $"les paysans bâtissent les 5 cases de palissade ({built})");

        int gates = 0;
        for (int c = 0; c < sim.Grid.Cells.Length; c++) if (sim.Grid.Cells[c] == CellType.Gate) gates++;
        Check(gates == 8, $"l'enceinte de départ a 4 portes de 2 cases ({gates} cases)");
        sim.Enqueue(new ToggleGatesCommand { Open = false });
        sim.Step();
        Check(!sim.GatesOpen, "les portes se ferment");

        int soldier = (int)UnitKind.ManAtArms;
        int before = sim.ModDamage[soldier];
        sim.Enqueue(new StartResearchCommand { Tech = _data.TechIndexOf("armes_affutees") });
        for (int t = 0; t < 20 * 120 && sim.ActiveTech >= 0; t++) sim.Step();
        while (sim.ActiveTech >= 0) sim.Step();
        Check(sim.ModDamage[soldier] == before + 10, $"Armes affûtées : +10 % de dégâts aux hommes d'armes ({sim.ModDamage[soldier]} %)");

        int lancier = UnitDefs.IndexOf("lancier"), cavalier = UnitDefs.IndexOf("cavalier"), troll = (int)UnitKind.Troll, halle = UnitDefs.IndexOf("hallebardier");
        Check(_data.Bonus(lancier, cavalier) == 300 && _data.Bonus(halle, troll) == 200 && _data.Bonus(lancier, troll) == 100,
            "bonus : lancier ×3 contre la cavalerie, hallebardier ×2 contre les trolls");
    }

    private static int CountKind(Simulation sim, UnitKind kind)
    {
        int n = 0;
        for (int i = 0; i < sim.HighWater; i++) if (sim.Alive[i] && sim.Kind[i] == (byte)kind) n++;
        return n;
    }

    private static void Benchmark(int enemies, int ticks)
    {
        Console.WriteLine($"\nPerformances : {enemies} ennemis, {ticks} ticks");
        var sim = new Simulation(42, _data);
        sim.Enqueue(new BenchmarkCommand { EnemyCount = enemies });
        for (int t = 0; t < 2 * Simulation.TicksPerSecond + 1; t++) sim.Step(); // laisser tout apparaître

        var sw = Stopwatch.StartNew();
        double worst = 0;
        for (int t = 0; t < ticks; t++)
        {
            double before = sw.Elapsed.TotalMilliseconds;
            sim.Step();
            worst = Math.Max(worst, sw.Elapsed.TotalMilliseconds - before);
        }
        sw.Stop();
        double avg = sw.Elapsed.TotalMilliseconds / ticks;
        Console.WriteLine($"  {sim.HordeCount + sim.PlayerUnitCount} unités vivantes : {avg:0.00} ms/tick en moyenne, {worst:0.00} ms au pire (budget : 50 ms)");
        Check(avg < 50, "la simulation tient 20 ticks par seconde");
    }
}
