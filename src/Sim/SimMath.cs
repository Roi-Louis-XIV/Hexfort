namespace Hexfort.Sim;

/// <summary>
/// Outils mathématiques déterministes. La simulation n'utilise que des entiers :
/// les positions sont en millimètres, le temps en ticks.
/// </summary>
public static class SimMath
{
    /// <summary>Racine carrée entière exacte (partie entière), identique sur toutes les machines.</summary>
    public static long ISqrt(long v)
    {
        if (v <= 0) return 0;
        // Math.Sqrt est correctement arrondi en IEEE 754, puis on corrige en entier pour garantir le résultat exact.
        long x = (long)System.Math.Sqrt((double)v);
        while (x * x > v) x--;
        while ((x + 1) * (x + 1) <= v) x++;
        return x;
    }

    public static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);

    public static int Abs(int v) => v < 0 ? -v : v;
}

/// <summary>
/// Générateur pseudo-aléatoire déterministe (xorshift64*). Ne jamais utiliser System.Random dans la simulation.
/// </summary>
public sealed class DetRng
{
    private ulong _state;

    public DetRng(ulong seed)
    {
        _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
    }

    public uint NextUInt()
    {
        _state ^= _state >> 12;
        _state ^= _state << 25;
        _state ^= _state >> 27;
        return (uint)((_state * 0x2545F4914F6CDD1DUL) >> 32);
    }

    /// <summary>Entier dans [min, maxExclusive).</summary>
    public int Range(int min, int maxExclusive)
    {
        if (maxExclusive <= min) return min;
        return min + (int)(NextUInt() % (uint)(maxExclusive - min));
    }
}
