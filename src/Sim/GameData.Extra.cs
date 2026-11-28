using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Hexfort.Sim;

/// <summary>Élément de fortification posé case par case (mur, porte, fossé, douve, pont, pièges…), lu dans buildings.json.</summary>
public sealed class FortType
{
    public int Index;
    public string Id, Name, TechId, Family;
    public int TechIndex = -1;
    public int Age = 1;
    public int[] Cost = new int[4];
    public int BuildTicks;
    public int Hp;
    public CellType Cell;
    public int Tier;                  // palier dans sa famille (palissade 1, pierre 2, impériale 3)
    public int TrapDamage, TrapStunTicks, TrapZoneMm;
    public int ContactDamagePerSecond;
    public bool RaisesHeight;         // talus : +1 de hauteur
}

/// <summary>Effet chiffré d'une technologie.</summary>
public struct Modifier
{
    public string Stat;
    public string Target;
    public int Percent;
}

public sealed partial class GameData
{
    public readonly List<FortType> Forts = new List<FortType>();
    public int[] BonusPercent;        // [attaquant * N + cible] : 100 = normal
    public int OrganizedWaveFrom = 10, RankDelayTicks = 100, BossKind = -1, BossEvery = 10, WaveGrowthPercent = 2;
    public bool River = true;
    public int Fords = 4, Hills = 12, HeightBonusMm = 2000, FordSpeedPercent = 60, FormationSpacingMm = 1200, ChargeDistanceMm = 5000;
    public readonly int[] CellSpeedPercent = new int[32]; // vitesse selon le type de case (100 = normale)
    public readonly List<(string Id, int Cells)> MapSizes = new List<(string, int)>();
    public int DefaultMapSize = 256;
    public bool FogOfWarDefault = true;
    public int StrategicViewMeters = 150;
    public int CoreVisionMm = 16000;

    internal static void ReadUnitExtra(UnitDef def, JsonElement u)
    {
        var tags = new List<string>();
        if (u.TryGetProperty("etiquettes", out JsonElement t)) foreach (JsonElement x in t.EnumerateArray()) tags.Add(x.GetString());
        def.Tags = tags.ToArray();
        def.FireImmune = tags.Contains("immunise_feu");
        def.ResistsBonus = u.TryGetProperty("resiste_bonus", out JsonElement rb) && rb.ValueKind == JsonValueKind.True;
        def.StructuresOnly = u.TryGetProperty("cible_structures_seulement", out JsonElement so) && so.ValueKind == JsonValueKind.True;
        def.ChargePercent = Int(u, "charge_mult_pourcent", 0);
        def.IgnoreArmorPercent = Int(u, "ignore_armure_pourcent", 0);
        def.ZoneMm = Mm(Dec(u, "zone_cases", 0m));
        def.MinRangeMm = Mm(Dec(u, "portee_min_cases", 0m));
        def.FireWeaknessPercent = Int(u, "faiblesse_feu_pourcent", 100);
        def.FireDamage = Str(u, "type_degats") == "feu";
        def.RegenPercentPerSecond = Int(u, "regen_pourcent_s", 0);
        def.WaveWeight = Int(u, "poids_vague", 0);
        def.WaveRank = Int(u, "rang", 1);
        def.FirstWave = Int(u, "premiere_vague", 1);
        def.VisionMm = Mm(Dec(u, "vision_cases", 10m));
        if (u.TryGetProperty("aura", out JsonElement a)) { def.AuraRadiusMm = Mm(Dec(a, "rayon_cases", 0m)); def.AuraPercent = Int(a, "degats_pourcent", 0); }
        if (u.TryGetProperty("soin", out JsonElement h)) { def.HealPerSecond = Int(h, "pv_s", 0); def.HealRadiusMm = Mm(Dec(h, "rayon_cases", 0m)); }
        if (u.TryGetProperty("brulure", out JsonElement b)) { def.BurnPerSecond = Int(b, "degats_s", 0); def.BurnTicks = Ticks(Dec(b, "duree_s", 0m)); }
    }

    private void LoadExtra(string dataDir, JsonElement settings, JsonElement units, JsonElement buildings, List<JsonElement> techList)
    {
        // Matrice des bonus : un bonus vise une étiquette ou un id d'unité.
        int n = Units.Length;
        BonusPercent = new int[n * n];
        for (int k = 0; k < BonusPercent.Length; k++) BonusPercent[k] = 100;
        using (JsonDocument enemies = Open(dataDir, "enemies.json"))
        {
            var byId = new Dictionary<string, JsonElement>();
            foreach (JsonElement u in units.GetProperty("unites").EnumerateArray()) byId[Str(u, "id")] = u.Clone();
            foreach (JsonElement e in enemies.RootElement.GetProperty("ennemis").EnumerateArray()) byId[Str(e, "id")] = e.Clone();
            for (int a = 0; a < n; a++)
            {
                if (!byId.TryGetValue(Units[a].Id, out JsonElement el) || !el.TryGetProperty("bonus", out JsonElement bonus)) continue;
                foreach (JsonElement bo in bonus.EnumerateArray())
                {
                    string against = Str(bo, "contre");
                    int mult = Int(bo, "mult_pourcent", 100);
                    for (int t = 0; t < n; t++)
                    {
                        UnitDef target = Units[t];
                        if (target.ResistsBonus) continue;
                        if (target.Id == against || Array.IndexOf(target.Tags, against) >= 0)
                            BonusPercent[a * n + t] = Math.Max(BonusPercent[a * n + t], mult);
                    }
                }
            }
        }

        // Effets des technologies.
        for (int k = 0; k < Techs.Count; k++)
        {
            if (!techList[k].TryGetProperty("modificateurs", out JsonElement mods)) continue;
            foreach (JsonElement m in mods.EnumerateArray())
                Techs[k].Mods.Add(new Modifier { Stat = Str(m, "stat"), Target = Str(m, "cible"), Percent = Int(m, "pourcent", 0) });
        }

        // Bâtiments : dépôts, fermes, repousse, production passive, emplacements de tour.
        string[] res = { "nourriture", "bois", "pierre", "or" };
        foreach (JsonElement b in buildings.GetProperty("batiments").EnumerateArray())
        {
            BuildingType bt = Buildings[BuildingIndexOf(Str(b, "id"))];
            if (b.TryGetProperty("depot", out JsonElement dep))
                foreach (JsonElement r in dep.EnumerateArray()) { int i = Array.IndexOf(res, r.GetString()); if (i >= 0) bt.Depot[i] = true; }
            if (b.TryGetProperty("ferme", out JsonElement f)) { bt.FarmStock = Int(f, "stock_nourriture", 300); bt.FarmReplantWood = Int(f, "replanter_bois", 30); }
            if (b.TryGetProperty("repousse", out JsonElement rg))
            {
                bt.RegrowCell = Str(rg, "ressource") == "baies" ? CellType.Berries : CellType.Tree;
                bt.RegrowRadius = Int(rg, "rayon_cases", 8);
                bt.RegrowTicks = Math.Max(1, Ticks(Dec(rg, "intervalle_s", 20m)));
            }
            if (b.TryGetProperty("production_passive_par_minute", out JsonElement pp)) bt.PassivePerMinute = Cost(pp);
            bt.PostSlots = Int(b, "emplacements_postes", 0);
            bt.VisionMm = Mm(Dec(b, "vision_cases", 6m));
        }

        // Fortifications et aménagements posables.
        JsonElement rules = buildings.GetProperty("regles");
        foreach (string list in new[] { "fortifications", "amenagements" })
        foreach (JsonElement f in buildings.GetProperty(list).EnumerateArray())
        {
            if (!(f.TryGetProperty("posable", out JsonElement po) && po.ValueKind == JsonValueKind.True)) continue;
            var ft = new FortType
            {
                Index = Forts.Count, Id = Str(f, "id"), Name = Str(f, "nom"), TechId = Str(f, "technologie"),
                Family = Str(f, "famille"), Tier = Int(f, "palier", 0), Age = Int(f, "age", 1),
                Cost = f.TryGetProperty("cout", out JsonElement c) && c.ValueKind == JsonValueKind.Object ? Cost(c) : new int[4],
                BuildTicks = Math.Max(1, Ticks(Dec(f, "temps_construction_s", 5m))),
                Hp = Int(f, "pv", 0),
                ContactDamagePerSecond = Int(f, "contact_degats_s", 0),
            };
            ft.TechIndex = TechIndexOf(ft.TechId);
            switch (Str(f, "case"))
            {
                case "mur": ft.Cell = CellType.Wall; break;
                case "porte": ft.Cell = CellType.Gate; break;
                case "fosse": ft.Cell = CellType.Ditch; break;
                case "douve": ft.Cell = CellType.Moat; break;
                case "pont": ft.Cell = CellType.Bridge; break;
                case "pont_levis": ft.Cell = CellType.Drawbridge; break;
                case "pieux": ft.Cell = CellType.Stakes; break;
                case "piege": ft.Cell = CellType.Trap; break;
                case "talus": ft.Cell = CellType.Empty; ft.RaisesHeight = true; break;
                default: continue;
            }
            if (f.TryGetProperty("piege", out JsonElement tr))
            {
                ft.TrapDamage = Int(tr, "degats", 0);
                ft.TrapStunTicks = Ticks(Dec(tr, "immobilise_s", 0m));
                ft.TrapZoneMm = Mm(Dec(tr, "zone_cases", 0m));
            }
            Forts.Add(ft);
        }

        // Vitesse selon les cases.
        for (int k = 0; k < CellSpeedPercent.Length; k++) CellSpeedPercent[k] = 100;
        if (rules.TryGetProperty("vitesse_sur_case_pourcent", out JsonElement sp))
        {
            CellSpeedPercent[(int)CellType.Ditch] = Int(sp, "fosse", 50);
            CellSpeedPercent[(int)CellType.Moat] = Int(sp, "douve", 25);
            CellSpeedPercent[(int)CellType.Stakes] = Int(sp, "pieux", 50);
            CellSpeedPercent[(int)CellType.Ford] = Int(sp, "gue", 60);
            CellSpeedPercent[(int)CellType.Drawbridge] = Int(sp, "pont_levis_leve", 25); // appliqué seulement s'il est levé
        }

        // Vagues.
        using (JsonDocument waves = Open(dataDir, "waves.json"))
        {
            JsonElement w = waves.RootElement;
            OrganizedWaveFrom = Int(w, "vague_organisee_des", 10);
            RankDelayTicks = Ticks(Dec(w, "delai_par_rang_s", 5m));
            WaveGrowthPercent = Int(w, "croissance_stats_pourcent_par_vague", 2);
            if (w.TryGetProperty("boss", out JsonElement boss))
            {
                BossKind = Array.FindIndex(Units, u => u.Id == Str(boss, "ennemi"));
                BossEvery = Math.Max(1, Int(boss, "toutes_les_n_vagues", 10));
            }
        }

        // Terrain et contrôle.
        River = !(settings.TryGetProperty("riviere", out JsonElement rv) && rv.ValueKind == JsonValueKind.False);
        Fords = Int(settings, "gues", 4);
        Hills = Int(settings, "collines", 12);
        HeightBonusMm = Mm(Dec(settings, "bonus_portee_hauteur_cases", 2m));
        FormationSpacingMm = Mm(Dec(settings, "espacement_formation_cases", 1.2m));
        ChargeDistanceMm = Mm(Dec(settings, "distance_charge_cases", 5m));

        // Carte et vue.
        if (settings.TryGetProperty("carte", out JsonElement map))
        {
            string def = Str(map, "par_defaut");
            foreach (JsonElement t in map.GetProperty("tailles").EnumerateArray())
            {
                MapSizes.Add((Str(t, "id"), Int(t, "cases", 256)));
                if (Str(t, "id") == def) DefaultMapSize = Int(t, "cases", 256);
            }
        }
        if (MapSizes.Count == 0) MapSizes.Add(("petite", 256));
        FogOfWarDefault = !(settings.TryGetProperty("brouillard_de_guerre_par_defaut", out JsonElement fog) && fog.ValueKind == JsonValueKind.False);
        StrategicViewMeters = Int(settings, "vue_strategique_a_partir_de_m", 150);
        CoreVisionMm = Mm(Dec(settings, "vision_centre_ville_cases", 16m));
    }

    public int Bonus(int attacker, int target) => BonusPercent == null ? 100 : BonusPercent[attacker * Units.Length + target];
}
