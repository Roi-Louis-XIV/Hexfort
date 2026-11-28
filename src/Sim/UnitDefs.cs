namespace Hexfort.Sim;

public enum UnitKind : byte
{
    ManAtArms = 0,
    Archer = 1,
    Goblin = 2,
    Orc = 3,
    Troll = 4,
    Peasant = 5,
}

public static class Teams
{
    public const int Player = 0;
    public const int Horde = 1;
}

/// <summary>
/// Caractéristiques d'un type d'unité. Toutes les valeurs sont entières :
/// distances en millimètres, vitesses en millimètres par tick, temps en ticks.
/// </summary>
public sealed class UnitDef
{
    public string Name;
    public int Team;
    public int MaxHp;
    public int Damage;
    public int CooldownTicks;
    public int RangeMm;
    public int SpeedMmPerTick;
    public int RadiusMm;
    public int StructureDamageMult; // multiplicateur contre les murs et le centre-ville
    public bool Ranged;
    public int ResearchPoints;      // points de recherche gagnés en tuant cette unité
    public int[] Cost = new int[4]; // nourriture, bois, pierre, or (voir ResourceKind)
}

/// <summary>
/// Table des unités du prototype, reprise du doc de conception (onglet Unités).
/// TODO : charger ces valeurs depuis un fichier de données (data/units.json) pour équilibrer sans recompiler.
/// </summary>
public static class UnitDefs
{
    public const int Count = 6;

    // Facteur global appliqué aux vitesses du doc (cases par seconde) pour un rendu lisible.
    private const int SpeedPercent = 60;

    private static int Speed(int casesPerSecond) =>
        casesPerSecond * 1000 / Simulation.TicksPerSecond * SpeedPercent / 100;

    private static int Ticks(int tenthsOfSecond) => tenthsOfSecond * Simulation.TicksPerSecond / 10;

    public static readonly UnitDef[] All =
    {
        new UnitDef { Name = "Homme d'armes", Team = Teams.Player, MaxHp = 100, Damage = 10, CooldownTicks = Ticks(15), RangeMm = 1200, SpeedMmPerTick = Speed(4), RadiusMm = 400, StructureDamageMult = 1, Ranged = false, ResearchPoints = 0, Cost = new[] { 50, 0, 0, 20 } },
        new UnitDef { Name = "Archer",        Team = Teams.Player, MaxHp = 60,  Damage = 7,  CooldownTicks = Ticks(15), RangeMm = 7000, SpeedMmPerTick = Speed(4), RadiusMm = 400, StructureDamageMult = 1, Ranged = true,  ResearchPoints = 0, Cost = new[] { 30, 40, 0, 0 } },
        new UnitDef { Name = "Gobelin",       Team = Teams.Horde,  MaxHp = 40,  Damage = 5,  CooldownTicks = Ticks(12), RangeMm = 1000, SpeedMmPerTick = Speed(5), RadiusMm = 300, StructureDamageMult = 1, Ranged = false, ResearchPoints = 1 },
        new UnitDef { Name = "Orque",         Team = Teams.Horde,  MaxHp = 150, Damage = 14, CooldownTicks = Ticks(15), RangeMm = 1200, SpeedMmPerTick = Speed(4), RadiusMm = 450, StructureDamageMult = 1, Ranged = false, ResearchPoints = 3 },
        new UnitDef { Name = "Troll",         Team = Teams.Horde,  MaxHp = 1200, Damage = 60, CooldownTicks = Ticks(30), RangeMm = 1800, SpeedMmPerTick = Speed(3), RadiusMm = 1100, StructureDamageMult = 4, Ranged = false, ResearchPoints = 10 },
        new UnitDef { Name = "Paysan",        Team = Teams.Player, MaxHp = 40,  Damage = 3,  CooldownTicks = Ticks(15), RangeMm = 1000, SpeedMmPerTick = Speed(4), RadiusMm = 350, StructureDamageMult = 1, Ranged = false, ResearchPoints = 0, Cost = new[] { 50, 0, 0, 0 } },
    };

    public static UnitDef Get(UnitKind kind) => All[(int)kind];
}
