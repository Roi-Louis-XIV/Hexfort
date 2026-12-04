using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Hexfort.Sim;

/// <summary>Type de bâtiment chargé depuis data/buildings.json. Index 0, 1, 2 des tableaux = niveaux 1, 2, 3.</summary>
public sealed class BuildingType
{
    public int Index;
    public string Id;
    public string Name;
    public int Age;
    public int SizeCells;
    public string TechId;
    public int TechIndex = -1;           // technologie qui débloque le bâtiment (-1 : aucune)
    public int[] Produces = new int[0];  // index des types d'unités formés ici
    public readonly int[] Hp = new int[3];
    public readonly int[][] Cost = new int[3][];   // null : ne se construit pas (centre-ville, donné au départ)
    public readonly int[] BuildTicks = new int[3];
    public readonly int[] EfficiencyPercent = { 100, 100, 100 };
    public readonly int[] Population = new int[3];
    public readonly int[] ProductionSlots = { 1, 1, 1 }; // unités formées en même temps
    public readonly int[] LevelTech = { -1, -1, -1 }; // recherche qui débloque chaque niveau
    public readonly bool[] Depot = new bool[4];        // ressources qu'on peut y déposer
    public int FarmStock, FarmReplantWood;             // ferme : nourriture par semis, bois pour ressemer
    public CellType RegrowCell = CellType.Empty;       // repousse d'arbres ou de baies autour
    public int RegrowRadius, RegrowTicks;
    public int[] PassivePerMinute;                     // production sans paysan
    public int PostSlots;                              // tours : unités postées
    public int VisionMm = 6000;                        // vision (brouillard de guerre)
}

/// <summary>Technologie ou recherche d'amélioration (data/techs.json).</summary>
public sealed class TechDef
{
    public int Index;
    public string Id;
    public string Name;
    public string Branch;
    public string Type;
    public int Age;
    public int ExclusiveIndex = -1;
    public int RequiresIndex = -1;
    public int BuildingIndex = -1; // pour les améliorations de bâtiment
    public int Level;              // niveau débloqué (améliorations de bâtiment)
    public int CostPr;
    public int DurationTicks;
    public string Effect;
    public readonly List<Modifier> Mods = new List<Modifier>();
}

public sealed class AgeDef
{
    public int Age;
    public string Name;
    public int[] Cost;        // coût pour atteindre cet âge (null pour l'âge I)
    public int DurationTicks;
}

/// <summary>
/// Toutes les données du jeu, lues dans le dossier data/. Les valeurs décimales des fichiers sont converties
/// une fois pour toutes en entiers (millimètres, ticks) avec des calculs en decimal : le résultat est identique
/// sur tous les PC, ce qui préserve le déterminisme.
/// </summary>
public sealed partial class GameData
{
    public UnitDef[] Units;
    public readonly List<BuildingType> Buildings = new List<BuildingType>();
    public readonly List<TechDef> Techs = new List<TechDef>();
    public AgeDef[] Ages;
    public int[] StartResources = { 400, 300, 200, 200 };
    public readonly List<(int Kind, int Count)> StartUnits = new List<(int, int)>();
    public int StartPopulationBonus;
    public int MaxQueue = 20;
    public int ExclusiveMultiplier = 5;
    public int ArchivesMultiplier = 2;
    public int ArchivesTech = -1;
    public int ArmorPercentPerPoint = 8;
    public int ArmorMaxPercent = 80;
    public int CoreBuildingIndex = -1;
    public int FleeRangeMm = 12000;      // les paysans fuient un ennemi plus proche que ça
    public int FleeTicks = 120;          // et reprennent le travail après ce délai sans ennemi
    public int BuilderBonusPercent = 60; // vitesse de chantier ajoutée par paysan en plus du premier
    public int MaxBuilders = 8;

    private readonly Dictionary<string, int> _buildingIndex = new Dictionary<string, int>();
    private readonly Dictionary<string, int> _techIndex = new Dictionary<string, int>();

    // Ordre imposé des premiers types : ce sont les valeurs de l'énumération UnitKind du prototype.
    private static readonly string[] FixedKinds = { "homme_d_armes", "archer", "gobelin", "orque", "troll", "paysan" };

    public int BuildingIndexOf(string id) => id != null && _buildingIndex.TryGetValue(id, out int i) ? i : -1;
    public int TechIndexOf(string id) => id != null && _techIndex.TryGetValue(id, out int i) ? i : -1;

    // ------------------------------------------------------------------ Recherche du dossier

    /// <summary>Cherche un dossier data/ contenant units.json, en remontant depuis le dossier courant et celui du programme.</summary>
    public static string FindDataDirectory()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            string dir = start;
            for (int depth = 0; depth < 8 && dir != null; depth++)
            {
                string candidate = Path.Combine(dir, "data");
                if (File.Exists(Path.Combine(candidate, "units.json"))) return candidate;
                dir = Path.GetDirectoryName(dir);
            }
        }
        return null;
    }

    // ------------------------------------------------------------------ Chargement

    public static GameData Load(string dataDir)
    {
        var data = new GameData();
        using JsonDocument settings = Open(dataDir, "partie.json");
        using JsonDocument units = Open(dataDir, "units.json");
        using JsonDocument enemies = Open(dataDir, "enemies.json");
        using JsonDocument buildings = Open(dataDir, "buildings.json");
        using JsonDocument techs = Open(dataDir, "techs.json");
        using JsonDocument ages = Open(dataDir, "ages.json");

        JsonElement s = settings.RootElement;
        int speedPercent = Int(s, "facteur_vitesse_pourcent", 100);
        decimal meleeReach = Dec(s, "portee_melee_en_plus_du_rayon_cases", 0.8m);
        decimal minRanged = Dec(s, "portee_minimale_tir_cases", 3m);
        data.MaxQueue = Int(s, "file_production_max", 20);
        data.StartPopulationBonus = Int(s, "population_offerte_au_depart", 0);
        data.StartResources = Cost(s.GetProperty("ressources_depart"));
        data.FleeRangeMm = Mm(Dec(s, "paysans_fuite_portee_cases", 12m));
        data.FleeTicks = Ticks(Dec(s, "paysans_fuite_duree_s", 6m));

        JsonElement rules = buildings.RootElement.GetProperty("regles");
        data.ArmorPercentPerPoint = Int(rules, "armure_reduction_par_point_pourcent", 8);
        data.ArmorMaxPercent = Int(rules, "armure_reduction_max_pourcent", 80);
        data.BuilderBonusPercent = Int(rules, "acceleration_par_paysan_pourcent", 60);
        data.MaxBuilders = Int(rules, "paysans_max_par_chantier", 8);
        data.ExclusiveMultiplier = Int(techs.RootElement, "multiplicateur_choix_non_pris", 5);
        data.ArchivesMultiplier = Int(techs.RootElement, "multiplicateur_avec_archives_royales", 2);

        // Unités : d'abord les 6 types du prototype dans l'ordre de UnitKind, puis toutes les autres.
        var all = new List<(JsonElement El, bool Horde)>();
        foreach (JsonElement u in units.RootElement.GetProperty("unites").EnumerateArray()) all.Add((u, false));
        foreach (JsonElement e in enemies.RootElement.GetProperty("ennemis").EnumerateArray()) all.Add((e, true));
        var ordered = new List<(JsonElement El, bool Horde)>();
        foreach (string id in FixedKinds)
        {
            int found = all.FindIndex(x => Str(x.El, "id") == id);
            if (found < 0) throw new InvalidDataException("Unité manquante dans data/ : " + id);
            ordered.Add(all[found]);
            all.RemoveAt(found);
        }
        ordered.AddRange(all);
        if (ordered.Count > 255) throw new InvalidDataException("Plus de 255 types d'unités.");

        data.Units = new UnitDef[ordered.Count];
        for (int k = 0; k < ordered.Count; k++)
        {
            data.Units[k] = ReadUnit(ordered[k].El, ordered[k].Horde, speedPercent, meleeReach, minRanged);
            ReadUnitExtra(data.Units[k], ordered[k].El);
        }

        // Technologies (index d'abord, pour résoudre les références ensuite).
        var techList = new List<JsonElement>();
        foreach (JsonElement t in techs.RootElement.GetProperty("technologies").EnumerateArray())
        {
            var def = new TechDef
            {
                Index = data.Techs.Count,
                Id = Str(t, "id"),
                Name = Str(t, "nom"),
                Branch = Str(t, "branche"),
                Type = Str(t, "type"),
                Age = Int(t, "age", 1),
                CostPr = Int(t, "cout_pr", 0),
                DurationTicks = Ticks(Dec(t, "duree_s", 0m)),
                Effect = Str(t, "effet"),
            };
            data._techIndex[def.Id] = def.Index;
            data.Techs.Add(def);
            techList.Add(t);
        }

        // Bâtiments.
        foreach (JsonElement b in buildings.RootElement.GetProperty("batiments").EnumerateArray())
        {
            var type = new BuildingType
            {
                Index = data.Buildings.Count,
                Id = Str(b, "id"),
                Name = Str(b, "nom"),
                Age = Int(b, "age", 1),
                SizeCells = Int(b, "taille_cases", 3),
                TechId = Str(b, "technologie"),
            };
            int baseTicks = Ticks(Dec(b, "temps_construction_s", 30m));
            int baseHp = Int(b, "pv", 1000);
            int[] baseCost = b.TryGetProperty("cout", out JsonElement c) && c.ValueKind == JsonValueKind.Object ? Cost(c) : null;
            for (int n = 0; n < 3; n++) { type.Hp[n] = baseHp; type.Cost[n] = baseCost; type.BuildTicks[n] = baseTicks; }
            if (b.TryGetProperty("niveaux", out JsonElement levels))
            {
                foreach (JsonElement lv in levels.EnumerateArray())
                {
                    int n = Int(lv, "niveau", 1) - 1;
                    if (n < 0 || n > 2) continue;
                    type.Hp[n] = Int(lv, "pv", baseHp);
                    type.EfficiencyPercent[n] = Int(lv, "efficacite_pourcent", 100);
                    type.Population[n] = Int(lv, "population", 0);
                    type.ProductionSlots[n] = System.Math.Max(1, Int(lv, "emplacements_production", 1));
                    if (lv.TryGetProperty("cout_construction", out JsonElement lc) && lc.ValueKind == JsonValueKind.Object) type.Cost[n] = Cost(lc);
                    if (lv.TryGetProperty("temps_construction_s", out JsonElement lt) && lt.ValueKind == JsonValueKind.Number) type.BuildTicks[n] = Ticks(lt.GetDecimal());
                    if (n > 0) type.LevelTech[n] = data.TechIndexOf(Str(lv, "technologie"));
                }
            }
            data._buildingIndex[type.Id] = type.Index;
            data.Buildings.Add(type);
        }
        data.CoreBuildingIndex = data.BuildingIndexOf("centre_ville");

        // Références croisées.
        for (int k = 0; k < data.Techs.Count; k++)
        {
            TechDef t = data.Techs[k];
            JsonElement el = techList[k];
            t.ExclusiveIndex = data.TechIndexOf(Str(el, "exclusif_avec"));
            t.RequiresIndex = data.TechIndexOf(Str(el, "requiert"));
            t.BuildingIndex = data.BuildingIndexOf(Str(el, "batiment"));
            if (t.BuildingIndex >= 0 && t.Id.EndsWith("_niveau_2")) t.Level = 2;
            if (t.BuildingIndex >= 0 && t.Id.EndsWith("_niveau_3")) t.Level = 3;
        }
        data.ArchivesTech = data.TechIndexOf("archives_royales");
        foreach (BuildingType b in data.Buildings)
        {
            b.TechIndex = data.TechIndexOf(b.TechId);
            var produced = new List<int>();
            for (int k = 0; k < data.Units.Length; k++)
                if (data.Units[k].BuildingId == b.Id) produced.Add(k);
            b.Produces = produced.ToArray();
        }
        for (int k = 0; k < data.Units.Length; k++) data.Units[k].TechIndex = data.TechIndexOf(data.Units[k].TechId);

        // Âges.
        var ageList = new List<AgeDef>();
        foreach (JsonElement a in ages.RootElement.GetProperty("ages").EnumerateArray())
        {
            ageList.Add(new AgeDef
            {
                Age = Int(a, "age", ageList.Count + 1),
                Name = Str(a, "nom"),
                Cost = a.TryGetProperty("cout_passage", out JsonElement ac) && ac.ValueKind == JsonValueKind.Object ? Cost(ac) : null,
                DurationTicks = Ticks(Dec(a, "duree_passage_s", 0m)),
            });
        }
        data.Ages = ageList.ToArray();

        // Unités de départ.
        foreach (JsonElement su in s.GetProperty("unites_depart").EnumerateArray())
        {
            string id = Str(su, "unite");
            int kind = Array.FindIndex(data.Units, u => u.Id == id);
            if (kind >= 0) data.StartUnits.Add((kind, Int(su, "nombre", 0)));
        }
        data.LoadExtra(dataDir, s, units.RootElement, buildings.RootElement, techList);
        return data;
    }

    private static UnitDef ReadUnit(JsonElement u, bool horde, int speedPercent, decimal meleeReach, decimal minRanged)
    {
        var def = new UnitDef
        {
            Id = Str(u, "id"),
            Name = Str(u, "nom"),
            Team = horde ? Teams.Horde : Teams.Player,
            Category = horde ? "horde" : Str(u, "categorie"),
            Age = Int(u, "age", 1),
            BuildingId = Str(u, "batiment"),
            TechId = Str(u, "technologie"),
            MaxHp = Math.Max(1, Int(u, "pv", 1)),
            Damage = Int(u, "degats", 0),
            CooldownTicks = Math.Max(1, Ticks(Dec(u, "cadence_s", 1m))),
            SpeedMmPerTick = Round(Dec(u, "vitesse_cases_s", 0m) * 1000m / Simulation.TicksPerSecond * speedPercent / 100m),
            RadiusMm = Mm(Dec(u, "rayon_cases", 0.4m)),
            ArmorMelee = Int(u, "armure_melee", 0),
            ArmorRanged = Int(u, "armure_distance", 0),
            StructureDamageMult = Int(u, "degats_structures_mult", 1),
            ResearchPoints = Int(u, "points_de_recherche", 0),
            TrainTicks = Ticks(Dec(u, "temps_formation_s", 0m)),
            Population = Int(u, "population", horde ? 0 : 1),
            Unique = u.TryGetProperty("unique", out JsonElement uq) && uq.ValueKind == JsonValueKind.True,
            Builder = u.TryGetProperty("constructeur", out JsonElement bu) && bu.ValueKind == JsonValueKind.True,
        };
        decimal range = Dec(u, "portee_cases", 0m);
        def.Ranged = range >= minRanged && def.Damage > 0;
        def.RangeMm = def.Ranged ? Mm(range) : Math.Max(def.RadiusMm + Mm(meleeReach), Mm(range) + def.RadiusMm);
        if (u.TryGetProperty("cout", out JsonElement c) && c.ValueKind == JsonValueKind.Object) def.Cost = Cost(c);
        return def;
    }

    // ------------------------------------------------------------------ Outils JSON

    internal static JsonDocument Open(string dir, string file)
    {
        string path = Path.Combine(dir, file);
        return JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
    }

    internal static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static decimal Dec(JsonElement e, string name, decimal fallback) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : fallback;

    internal static int Int(JsonElement e, string name, int fallback) => Round(Dec(e, name, fallback));

    internal static int Round(decimal d) => (int)Math.Round(d, MidpointRounding.AwayFromZero);
    internal static int Mm(decimal cases) => Round(cases * Grid.CellMm);
    internal static int Ticks(decimal seconds) => Round(seconds * Simulation.TicksPerSecond);

    internal static int[] Cost(JsonElement c) => new[]
    {
        Int(c, "nourriture", 0), Int(c, "bois", 0), Int(c, "pierre", 0), Int(c, "or", 0),
    };
}
