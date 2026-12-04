namespace Hexfort.Sim;

/// <summary>
/// Effets chiffrés des technologies (techs.json, « modificateurs »), recalculés à chaque recherche terminée.
/// Chaque valeur est un pourcentage ajouté (+10 = 10 % de plus). Cibles : tous, une catégorie, un id d'unité,
/// un id de bâtiment (formation), une ressource (récolte).
/// </summary>
public sealed partial class Simulation
{
    public int[] ModDamage = new int[0], ModArmor = new int[0], ModRange = new int[0], ModHp = new int[0],
                 ModSpeed = new int[0], ModTrain = new int[0], ModCharge = new int[0];
    public readonly int[] ModGather = new int[4];
    public int ModCarry, ModPopulation, ModUnitCost, ModCost, ModResearch, ModWallHp, ModBuildingHp, ModBuild, ModWallRange;
    public bool FarmInfinite, ForestsRegrow, ResourcesInexhaustible;

    private void RecomputeModifiers()
    {
        int n = UnitDefs.Count;
        ModDamage = new int[n]; ModArmor = new int[n]; ModRange = new int[n]; ModHp = new int[n];
        ModSpeed = new int[n]; ModTrain = new int[n]; ModCharge = new int[n];
        for (int r = 0; r < 4; r++) ModGather[r] = 0;
        ModCarry = ModPopulation = ModUnitCost = ModCost = ModResearch = ModWallHp = ModBuildingHp = ModBuild = ModWallRange = 0;
        FarmInfinite = ForestsRegrow = ResourcesInexhaustible = false;
        if (Data == null) return;
        string[] res = { "nourriture", "bois", "pierre", "or" };

        for (int t = 0; t < Data.Techs.Count; t++)
        {
            if (TechState[t] != TechDone) continue;
            foreach (Modifier m in Data.Techs[t].Mods)
            {
                switch (m.Stat)
                {
                    case "degats": AddPerUnit(ModDamage, m); break;
                    case "armure": AddPerUnit(ModArmor, m); break;
                    case "portee": AddPerUnit(ModRange, m); break;
                    case "pv": AddPerUnit(ModHp, m); break;
                    case "vitesse": AddPerUnit(ModSpeed, m); break;
                    case "formation": AddPerUnit(ModTrain, m); break;
                    case "charge": AddPerUnit(ModCharge, m); break;
                    case "recolte":
                        for (int r = 0; r < 4; r++) if (m.Target == "toutes" || m.Target == "tous" || m.Target == res[r]) ModGather[r] += m.Percent;
                        break;
                    case "transport": ModCarry += m.Percent; break;
                    case "population": ModPopulation += m.Percent; break;
                    case "cout_unites": ModUnitCost += m.Percent; break;
                    case "cout": ModCost += m.Percent; break;
                    case "recherche": ModResearch += m.Percent; break;
                    case "pv_murs": ModWallHp += m.Percent; break;
                    case "pv_batiments": ModBuildingHp += m.Percent; break;
                    case "construction": ModBuild += m.Percent; break;
                    case "portee_murs": ModWallRange += m.Percent; break;
                    case "ferme_inepuisable": FarmInfinite = true; break;
                    case "forets_repoussent": ForestsRegrow = true; break;
                    case "ressources_inepuisables": ResourcesInexhaustible = true; break;
                }
            }
        }
    }

    /// <summary>Ajoute un pourcentage aux unités du joueur visées : toutes, une catégorie, un id d'unité ou le bâtiment qui les forme.</summary>
    private static void AddPerUnit(int[] table, Modifier m)
    {
        for (int k = 0; k < table.Length; k++)
        {
            UnitDef d = UnitDefs.All[k];
            if (d.Team != Teams.Player) continue;
            if (m.Target == "tous" || m.Target == d.Category || m.Target == d.Id || m.Target == d.BuildingId)
                table[k] += m.Percent;
        }
    }

    /// <summary>Coût après réductions (une réduction ne descend jamais sous 10 % du prix).</summary>
    private int[] ScaledCost(int[] cost, bool unit)
    {
        if (cost == null) return null;
        int pct = System.Math.Max(10, 100 + ModCost + (unit ? ModUnitCost : 0));
        if (pct == 100) return cost;
        var c = new int[4];
        for (int r = 0; r < 4; r++) c[r] = cost[r] * pct / 100;
        return c;
    }

    public int[] UnitCost(int kind) => ScaledCost(UnitDefs.All[kind].Cost, true);
}
