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
}
