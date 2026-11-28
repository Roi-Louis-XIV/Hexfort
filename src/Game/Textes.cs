using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Hexfort.Game;

/// <summary>
/// Textes de l'interface, lus dans data/textes/&lt;langue&gt;.json. Aucun texte affiché ne doit être écrit en dur dans le code.
/// Une clé absente s'affiche entre crochets, pour la repérer facilement.
/// </summary>
public static class Textes
{
    private static readonly Dictionary<string, string> _textes = new Dictionary<string, string>();

    public static void Charger(string dossierData, string langue = "fr")
    {
        _textes.Clear();
        string chemin = Path.Combine(dossierData, "textes", langue + ".json");
        if (!File.Exists(chemin)) return;
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(chemin));
        foreach (JsonProperty p in doc.RootElement.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.String) _textes[p.Name] = p.Value.GetString();
    }

    public static string T(string cle, params object[] valeurs)
    {
        if (string.IsNullOrEmpty(cle)) return "";
        if (!_textes.TryGetValue(cle, out string modele)) return "[" + cle + "]";
        return valeurs.Length == 0 ? modele : string.Format(modele, valeurs);
    }

    /// <summary>Coût lisible, par exemple « 50 nourr., 20 or ».</summary>
    public static string Cout(int[] cout)
    {
        if (cout == null) return T("gratuit");
        string[] cles = { "res_n", "res_b", "res_p", "res_o" };
        var parts = new List<string>();
        for (int r = 0; r < 4; r++) if (cout[r] > 0) parts.Add(T(cles[r], cout[r]));
        return parts.Count == 0 ? T("gratuit") : string.Join(", ", parts);
    }
}
