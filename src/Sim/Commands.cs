namespace Hexfort.Sim;

/// <summary>
/// Ordres des joueurs. En multijoueur (lockstep), ce sont les seules données échangées sur le réseau :
/// chaque PC applique les mêmes commandes au même tick et obtient exactement le même résultat.
/// </summary>
public abstract class Command
{
    public int PlayerId;
}

public sealed class MoveCommand : Command
{
    public int[] Units;
    public int[] Generations;
    public int TargetXMm;
    public int TargetYMm;
    public bool AttackMove;  // charge : combattre tout ce qu'on croise en chemin
    public byte Formation;   // 0 libre, 1 ligne, 2 colonne, 3 carré
}

public sealed class BuildWallsCommand : Command
{
    public int[] Cells;
}

public sealed class SpawnUnitsCommand : Command
{
    public UnitKind Kind;
    public int Count;
}

public sealed class NextWaveCommand : Command
{
}

public sealed class SetWaveScaleCommand : Command
{
    public int Percent;
}

public sealed class BenchmarkCommand : Command
{
    public int EnemyCount;
}

/// <summary>Envoie des paysans récolter une case de ressource (arbre, baies, pierre, or).</summary>
public sealed class HarvestCommand : Command
{
    public int[] Units;
    public int[] Generations;
    public int Cell;
}

/// <summary>Ajoute des ressources (outil de test du prototype).</summary>
public sealed class AddResourcesCommand : Command
{
    public int Amount;
    public int ResearchPoints;
}

/// <summary>Pose un bâtiment (index dans GameData.Buildings), coin en haut à gauche sur la case (CellX, CellY).</summary>
public sealed class PlaceBuildingCommand : Command
{
    public int BuildingType;
    public int CellX;
    public int CellY;
    public int[] Builders;            // paysans envoyés aussitôt sur le chantier (facultatif)
    public int[] BuilderGenerations;
}

/// <summary>Envoie des paysans travailler sur un chantier (index dans Simulation.Buildings).</summary>
public sealed class ConstructCommand : Command
{
    public int[] Units;
    public int[] Generations;
    public int Building;
}

/// <summary>Ajoute des unités à la file de production d'un bâtiment (paiement à l'ajout).</summary>
public sealed class TrainUnitsCommand : Command
{
    public int Building;
    public int Kind;
    public int Count;
}

/// <summary>Lance une recherche (index dans GameData.Techs).</summary>
public sealed class StartResearchCommand : Command
{
    public int Tech;
}

/// <summary>Lance le passage à l'âge suivant, au centre-ville.</summary>
public sealed class AdvanceAgeCommand : Command
{
}

/// <summary>Pose des chantiers de fortification (mur, porte, fossé, douve, pont, pièges…) sur une liste de cases.</summary>
public sealed class BuildFortCommand : Command
{
    public int FortType;      // index dans GameData.Forts
    public int[] Cells;
    public int[] Builders;
    public int[] BuilderGenerations;
}

/// <summary>Améliore des murs ou des portes au palier suivant (palissade → pierre → muraille impériale), en payant la différence.</summary>
public sealed class UpgradeWallsCommand : Command
{
    public int[] Cells;
}

/// <summary>Ouvre ou ferme toutes les portes et abaisse ou lève tous les ponts-levis.</summary>
public sealed class ToggleGatesCommand : Command
{
    public bool Open;
}

/// <summary>Envoie des paysans sur les chantiers de fortification autour d'une case.</summary>
public sealed class ConstructSitesCommand : Command
{
    public int[] Units;
    public int[] Generations;
    public int Cell;
}

/// <summary>Posture : 0 agressive, 1 défensive, 2 tenir la position.</summary>
public sealed class SetStanceCommand : Command
{
    public int[] Units;
    public int[] Generations;
    public int Stance;
}

/// <summary>Poste des unités dans une tour.</summary>
public sealed class GarrisonCommand : Command
{
    public int[] Units;
    public int[] Generations;
    public int Building;
}

/// <summary>Point de ralliement des unités qui sortent d'un bâtiment.</summary>
public sealed class SetRallyCommand : Command
{
    public int Building;
    public int XMm;
    public int YMm;
}
