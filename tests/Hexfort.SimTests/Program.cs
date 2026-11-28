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

    public static int Main(string[] args)
    {
        Console.WriteLine("=== Tests de la simulation Hexfort ===");

        TestIntegerSqrt();
        TestDeterminism();
        TestDifferentSeedsDiffer();
        TestWavesArrive();
        TestEconomy();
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
        var a = new Simulation(12345);
        var b = new Simulation(12345);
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
        var a = new Simulation(1);
        var b = new Simulation(2);
        for (int t = 0; t < 100; t++) { a.Step(); b.Step(); }
        Check(a.StateHash != b.StateHash, "deux graines différentes donnent deux parties différentes");
    }

    private static void TestWavesArrive()
    {
        Console.WriteLine("\nVagues");
        var sim = new Simulation(7);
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
        var sim = new Simulation(99);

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

    private static int CountKind(Simulation sim, UnitKind kind)
    {
        int n = 0;
        for (int i = 0; i < sim.HighWater; i++) if (sim.Alive[i] && sim.Kind[i] == (byte)kind) n++;
        return n;
    }

    private static void Benchmark(int enemies, int ticks)
    {
        Console.WriteLine($"\nPerformances : {enemies} ennemis, {ticks} ticks");
        var sim = new Simulation(42);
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
