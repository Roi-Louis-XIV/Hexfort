using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Hexfort.Game;

/// <summary>
/// Raccourcis clavier : valeurs par défaut dans data/touches.json, choix du joueur dans user://touches.json
/// (modifiables dans Options). Les touches sont des positions physiques : le même emplacement sur AZERTY et QWERTY.
/// </summary>
public static class Raccourcis
{
    private static readonly List<string> _ordre = new List<string>();
    private static readonly Dictionary<string, Key> _touches = new Dictionary<string, Key>();
    private static readonly Dictionary<string, Key> _defaut = new Dictionary<string, Key>();
    private const string FichierJoueur = "user://touches.json";

    public static IReadOnlyList<string> Actions => _ordre;

    public static void Charger(string dossierData)
    {
        _ordre.Clear(); _touches.Clear(); _defaut.Clear();
        string chemin = Path.Combine(dossierData, "touches.json");
        if (File.Exists(chemin))
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(chemin));
            foreach (JsonElement t in doc.RootElement.GetProperty("touches").EnumerateArray())
            {
                string action = t.GetProperty("action").GetString();
                if (!Enum.TryParse(t.GetProperty("touche").GetString(), out Key key)) continue;
                _ordre.Add(action);
                _defaut[action] = key;
                _touches[action] = key;
            }
        }
        string perso = ProjectSettings.GlobalizePath(FichierJoueur);
        if (File.Exists(perso))
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(perso));
            foreach (JsonProperty p in doc.RootElement.EnumerateObject())
                if (_touches.ContainsKey(p.Name) && Enum.TryParse(p.Value.GetString(), out Key key)) _touches[p.Name] = key;
        }
    }

    public static void Enregistrer()
    {
        var dict = new Dictionary<string, string>();
        foreach (string a in _ordre) dict[a] = _touches[a].ToString();
        File.WriteAllText(ProjectSettings.GlobalizePath(FichierJoueur), JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static void Reinitialiser()
    {
        foreach (string a in _ordre) _touches[a] = _defaut[a];
        Enregistrer();
    }

    /// <summary>Action associée à une touche physique, ou null.</summary>
    public static string Action(Key physique)
    {
        foreach (string a in _ordre) if (_touches[a] == physique) return a;
        return null;
    }

    public static Key Touche(string action) => _touches.TryGetValue(action, out Key k) ? k : Key.None;

    /// <summary>Touche maintenue (caméra).</summary>
    public static bool Enfoncee(string action) => _touches.TryGetValue(action, out Key k) && k != Key.None && Input.IsPhysicalKeyPressed(k);

    /// <summary>Nom affiché de la touche, selon la disposition du clavier du joueur (W s'affiche Z sur AZERTY).</summary>
    public static string Nom(string action)
    {
        Key k = Touche(action);
        if (k == Key.None) return "—";
        Key local = DisplayServer.KeyboardGetKeycodeFromPhysical(k);
        return OS.GetKeycodeString(local != Key.None ? local : k);
    }

    /// <summary>Attribue une touche ; si une autre action l'utilisait, elle prend l'ancienne touche (échange).</summary>
    public static void Attribuer(string action, Key touche)
    {
        if (!_touches.ContainsKey(action)) return;
        Key ancienne = _touches[action];
        foreach (string a in _ordre)
            if (a != action && _touches[a] == touche) _touches[a] = ancienne;
        _touches[action] = touche;
        Enregistrer();
    }
}
