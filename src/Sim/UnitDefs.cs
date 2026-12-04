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
    public string Id;
    public string Name;
    public string Category;
    public int Age = 1;
    public string BuildingId;       // bâtiment qui forme cette unité
    public string TechId;           // technologie requise (null : aucune)
    public int TechIndex = -1;
    public int TrainTicks;
    public int Population = 1;
    public int ArmorMelee;
    public int ArmorRanged;
    public bool Unique;
    public bool Builder;            // construit et répare (paysan, ingénieur)
    // Combat avancé (data/units.json et enemies.json)
    public string[] Tags = new string[0];
    public bool ResistsBonus;        // insensible aux bonus adverses (cavalerie lourde contre les piques)
    public int ChargePercent;        // multiplicateur du premier coup après une course (0 : pas de charge)
    public int AuraRadiusMm, AuraPercent;
    public int HealPerSecond, HealRadiusMm;
    public int BurnPerSecond, BurnTicks;
    public int IgnoreArmorPercent;
    public int ZoneMm;               // rayon des dégâts de zone (0 : une seule cible)
    public int MinRangeMm;
    public int FireWeaknessPercent = 100;
    public bool FireDamage;          // dégâts de feu
    public bool FireImmune;
    public bool StructuresOnly;      // n'attaque que les murs, portes et bâtiments (bélier)
    public int RegenPercentPerSecond;
    public int WaveWeight, WaveRank, FirstWave;
    public int VisionMm = 10000;     // rayon de vision (brouillard de guerre, géré par l'affichage)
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
/// Table des types d'unités. Normalement remplie depuis data/ (GameData.Load, puis Use) ;
/// la petite table intégrée ne sert que si les fichiers sont introuvables.
/// Les 6 premiers types gardent l'ordre de UnitKind.
/// </summary>
public static class UnitDefs
{
    public static int Count => All.Length;

    public static void Use(GameData data) => All = data.Units;

    public static int IndexOf(string id)
    {
        for (int k = 0; k < All.Length; k++) if (All[k].Id == id) return k;
        return -1;
    }

    // Facteur global appliqué aux vitesses du doc (cases par seconde) pour un rendu lisible.
    private const int SpeedPercent = 60;

    private static int Speed(int casesPerSecond) =>
        casesPerSecond * 1000 / Simulation.TicksPerSecond * SpeedPercent / 100;

    private static int Ticks(int tenthsOfSecond) => tenthsOfSecond * Simulation.TicksPerSecond / 10;

    public static UnitDef[] All =
    {
        new UnitDef { Id = "homme_d_armes", Name = "Homme d'armes", Team = Teams.Player, MaxHp = 100, Damage = 10, CooldownTicks = Ticks(15), RangeMm = 1200, SpeedMmPerTick = Speed(4), RadiusMm = 400, StructureDamageMult = 1, Ranged = false, ResearchPoints = 0, Cost = new[] { 50, 0, 0, 20 } },
        new UnitDef { Id = "archer", Name = "Archer",        Team = Teams.Player, MaxHp = 60,  Damage = 7,  CooldownTicks = Ticks(15), RangeMm = 7000, SpeedMmPerTick = Speed(4), RadiusMm = 400, StructureDamageMult = 1, Ranged = true,  ResearchPoints = 0, Cost = new[] { 30, 40, 0, 0 } },
        new UnitDef { Id = "gobelin", Name = "Gobelin",       Team = Teams.Horde,  MaxHp = 40,  Damage = 5,  CooldownTicks = Ticks(12), RangeMm = 1000, SpeedMmPerTick = Speed(5), RadiusMm = 300, StructureDamageMult = 1, Ranged = false, ResearchPoints = 1 },
        new UnitDef { Id = "orque", Name = "Orque",         Team = Teams.Horde,  MaxHp = 150, Damage = 14, CooldownTicks = Ticks(15), RangeMm = 1200, SpeedMmPerTick = Speed(4), RadiusMm = 450, StructureDamageMult = 1, Ranged = false, ResearchPoints = 3 },
        new UnitDef { Id = "troll", Name = "Troll",         Team = Teams.Horde,  MaxHp = 1200, Damage = 60, CooldownTicks = Ticks(30), RangeMm = 1800, SpeedMmPerTick = Speed(3), RadiusMm = 1100, StructureDamageMult = 4, Ranged = false, ResearchPoints = 10 },
        new UnitDef { Id = "paysan", Name = "Paysan",        Team = Teams.Player, MaxHp = 40,  Damage = 3,  CooldownTicks = Ticks(15), RangeMm = 1000, SpeedMmPerTick = Speed(4), RadiusMm = 350, StructureDamageMult = 1, Ranged = false, ResearchPoints = 0, Cost = new[] { 50, 0, 0, 0 } },
    };

    public static UnitDef Get(UnitKind kind) => All[(int)kind];
}
