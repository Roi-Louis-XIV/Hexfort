using System.Collections.Generic;
using Godot;
using Hexfort.Sim;

namespace Hexfort.Game;

/// <summary>
/// Brouillard de guerre du joueur local, calculé par l'affichage (il ne touche pas à la simulation, qui reste identique
/// sur tous les PC). Trois états par zone de 2 × 2 m : jamais vue (noire), déjà vue (assombrie), visible (claire).
/// La horde n'est dessinée que dans les zones visibles. Désactivable à la création de la partie.
/// </summary>
public sealed class FogOfWar
{
    public const int CellsPerFog = 2;      // une zone de brouillard = 2 × 2 cases
    public bool Enabled { get; }
    public readonly int Size;              // zones par côté

    private readonly byte[] _visible;
    private readonly bool[] _explored;
    private readonly byte[] _stamped;      // plus grand rayon déjà appliqué depuis cette zone (évite les doublons)
    private readonly byte[] _pixels;
    private readonly Dictionary<int, int[]> _discs = new Dictionary<int, int[]>();
    private Image _image;
    private ImageTexture _texture;

    public FogOfWar(Node3D parent, int mapCells, bool enabled)
    {
        Enabled = enabled;
        Size = mapCells / CellsPerFog;
        _visible = new byte[Size * Size];
        _explored = new bool[Size * Size];
        _stamped = new byte[Size * Size];
        _pixels = new byte[Size * Size * 4];
        if (!enabled) return;

        _image = Image.CreateFromData(Size, Size, false, Image.Format.Rgba8, _pixels);
        _texture = ImageTexture.CreateFromImage(_image);
        // Un voile transparent au-dessus du terrain (y = 7 m), étiré sur toute la carte.
        // PlaneMesh : u suit +X et v suit +Z, donc le pixel (x, y) recouvre la zone (x, y).
        var plane = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(mapCells, mapCells) },
            Position = new Vector3(mapCells / 2f, 7f, mapCells / 2f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoTexture = _texture,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.Linear,
            },
        };
        parent.AddChild(plane);
    }

    public bool IsVisibleMm(int xMm, int yMm)
    {
        if (!Enabled) return true;
        int fx = Mathf.Clamp(xMm / (1000 * CellsPerFog), 0, Size - 1);
        int fy = Mathf.Clamp(yMm / (1000 * CellsPerFog), 0, Size - 1);
        return _visible[fy * Size + fx] != 0;
    }

    /// <summary>Recalcule la vision à partir des unités, bâtiments et du centre-ville du joueur, puis met à jour le voile.</summary>
    public void Update(Simulation sim)
    {
        if (!Enabled) return;
        System.Array.Clear(_visible, 0, _visible.Length);
        System.Array.Clear(_stamped, 0, _stamped.Length);

        GameData data = sim.Data;
        Stamp(sim.CoreCenterXMm, sim.CoreCenterYMm, data != null ? data.CoreVisionMm : 16000);
        foreach (Building b in sim.Buildings)
        {
            if (!b.Alive) continue;
            int vision = data != null ? data.Buildings[b.Type].VisionMm : 6000;
            Stamp((b.CellX * 2 + b.Size) * 500, (b.CellY * 2 + b.Size) * 500, vision + b.Size * 500);
        }
        for (int i = 0; i < sim.HighWater; i++)
        {
            if (!sim.Alive[i]) continue;
            UnitDef def = UnitDefs.All[sim.Kind[i]];
            if (def.Team != Teams.Player) continue;
            int vision = def.VisionMm + (sim.Posted[i] ? 4000 : 0);
            Stamp(sim.X[i], sim.Y[i], vision);
        }

        // Voile : noir opaque jamais vu, noir à 55 % déjà vu, transparent visible.
        for (int k = 0; k < _visible.Length; k++)
        {
            if (_visible[k] != 0) _explored[k] = true;
            _pixels[k * 4 + 3] = _visible[k] != 0 ? (byte)0 : (_explored[k] ? (byte)140 : (byte)250);
        }
        _image.SetData(Size, Size, false, Image.Format.Rgba8, _pixels);
        _texture.Update(_image);
    }

    private void Stamp(int xMm, int yMm, int visionMm)
    {
        int fx = Mathf.Clamp(xMm / (1000 * CellsPerFog), 0, Size - 1);
        int fy = Mathf.Clamp(yMm / (1000 * CellsPerFog), 0, Size - 1);
        int radius = Mathf.Clamp(visionMm / (1000 * CellsPerFog), 1, 60);
        int origin = fy * Size + fx;
        if (_stamped[origin] >= radius) return; // une unité voisine a déjà éclairé au moins autant depuis cette zone
        _stamped[origin] = (byte)radius;
        int[] disc = Disc(radius);
        for (int k = 0; k < disc.Length; k += 2)
        {
            int x = fx + disc[k], y = fy + disc[k + 1];
            if (x < 0 || y < 0 || x >= Size || y >= Size) continue;
            _visible[y * Size + x] = 1;
        }
    }

    private int[] Disc(int radius)
    {
        if (_discs.TryGetValue(radius, out int[] disc)) return disc;
        var list = new List<int>();
        for (int dy = -radius; dy <= radius; dy++)
        for (int dx = -radius; dx <= radius; dx++)
            if (dx * dx + dy * dy <= radius * radius) { list.Add(dx); list.Add(dy); }
        disc = list.ToArray();
        _discs[radius] = disc;
        return disc;
    }
}
