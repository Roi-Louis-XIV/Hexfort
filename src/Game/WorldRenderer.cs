using System.Collections.Generic;
using Godot;
using Hexfort.Sim;

namespace Hexfort.Game;

/// <summary>
/// Affiche le décor : sol, rochers, murs (couleur selon leur état), centre-ville, aperçu de construction, lumière.
/// </summary>
public partial class WorldRenderer : Node3D
{
    private MultiMesh _walls;
    private float[] _wallBuffer = new float[0];
    private int _wallVersion = -1;
    private MultiMesh _ghost;
    private readonly MultiMesh[] _resources = new MultiMesh[4]; // nourriture, bois, pierre, or
    private int _resourceVersion = -1;
    private MeshInstance3D _core;
    private MultiMesh _buildings;
    private MultiMesh _cells;               // portes, fossés, douves, ponts, pièges, eau, gués, chantiers, collines
    private float[] _cellBuffer = new float[0];
    private int _cellVersion = -1;
    private float[] _buildingBuffer = new float[0];

    public void Build(Simulation sim)
    {
        Grid grid = sim.Grid;
        float size = grid.Width;

        // Lumière et ambiance.
        var sun = new DirectionalLight3D { ShadowEnabled = true, LightEnergy = 1.1f };
        sun.RotationDegrees = new Vector3(-50f, -35f, 0f);
        AddChild(sun);

        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.55f, 0.68f, 0.82f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.75f, 0.78f, 0.85f),
            AmbientLightEnergy = 0.6f,
        };
        AddChild(new WorldEnvironment { Environment = env });

        // Sol.
        var ground = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(size, size) },
            Position = new Vector3(size / 2f, 0f, size / 2f),
        };
        ground.MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.6f, 0.3f) };
        AddChild(ground);

        // Rochers (statiques).
        var rockCells = new List<int>();
        for (int i = 0; i < grid.Cells.Length; i++) if (grid.Cells[i] == CellType.Rock) rockCells.Add(i);
        var rocks = CreateMultiMesh(new BoxMesh { Size = new Vector3(1f, 1.4f, 1f) }, new Color(0.47f, 0.45f, 0.43f), false, false);
        rocks.InstanceCount = rockCells.Count;
        for (int k = 0; k < rockCells.Count; k++)
        {
            int c = rockCells[k];
            float h = 0.8f + (c * 7919 % 100) / 100f;
            var basis = Basis.Identity.Scaled(new Vector3(1f, h, 1f));
            rocks.SetInstanceTransform(k, new Transform3D(basis, new Vector3(grid.CellX(c) + 0.5f, 0.7f * h, grid.CellY(c) + 0.5f)));
        }

        // Ressources : baies, arbres, pierre, or.
        _resources[(int)ResourceKind.Food] = CreateMultiMesh(new SphereMesh { Radius = 0.45f, Height = 0.8f, RadialSegments = 6, Rings = 3 }, new Color(0.62f, 0.15f, 0.25f), false, false);
        _resources[(int)ResourceKind.Wood] = CreateMultiMesh(new CylinderMesh { TopRadius = 0f, BottomRadius = 0.7f, Height = 2.8f, RadialSegments = 5, Rings = 1 }, new Color(0.16f, 0.36f, 0.18f), false, false);
        _resources[(int)ResourceKind.Stone] = CreateMultiMesh(new BoxMesh { Size = new Vector3(0.95f, 1.1f, 0.95f) }, new Color(0.66f, 0.65f, 0.62f), false, false);
        _resources[(int)ResourceKind.Gold] = CreateMultiMesh(new BoxMesh { Size = new Vector3(0.9f, 0.9f, 0.9f) }, new Color(0.93f, 0.75f, 0.2f), false, false);

        // Murs : la couleur d'instance indique leur état.
        _walls = CreateMultiMesh(new BoxMesh { Size = new Vector3(1f, 2.2f, 1f) }, Colors.White, true, false);

        // Aperçu des murs en construction.
        _ghost = CreateMultiMesh(new BoxMesh { Size = new Vector3(1f, 2.2f, 1f) }, new Color(0.4f, 0.8f, 1f, 0.45f), false, true);

        // Centre-ville.
        _core = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(6f, 4f, 6f) },
            Position = new Vector3(sim.CoreCenterXMm / 1000f, 2f, sim.CoreCenterYMm / 1000f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.4f, 0.75f) },
        };
        AddChild(_core);
        var tower = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0f, BottomRadius = 2.2f, Height = 3f, RadialSegments = 4 },
            Position = new Vector3(sim.CoreCenterXMm / 1000f, 5.5f, sim.CoreCenterYMm / 1000f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.2f, 0.32f, 0.6f) },
        };
        AddChild(tower);
    }

    private MultiMesh CreateMultiMesh(PrimitiveMesh mesh, Color color, bool useColors, bool transparent)
    {
        var material = new StandardMaterial3D { AlbedoColor = color };
        if (useColors) material.VertexColorUseAsAlbedo = true;
        if (transparent)
        {
            material.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
            material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
        }
        mesh.Material = material;
        var multiMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = useColors,
            Mesh = mesh,
        };
        var instance = new MultiMeshInstance3D { Multimesh = multiMesh };
        if (transparent) instance.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        AddChild(instance);
        return multiMesh;
    }

    /// <summary>
    /// Bâtiments : un bloc par bâtiment, haut de 2 à 4 m selon sa taille. Couleur bois pendant la construction,
    /// pierre ensuite, qui rougit avec les dégâts. (Remplacé plus tard par les modèles Blender.)
    /// </summary>
    private void RenderBuildings(Simulation sim)
    {
        if (_buildings == null)
        {
            var mesh = new BoxMesh { Size = Vector3.One };
            mesh.Material = new StandardMaterial3D { VertexColorUseAsAlbedo = true };
            _buildings = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh };
            AddChild(new MultiMeshInstance3D { Multimesh = _buildings });
        }
        int count = 0;
        foreach (Building b in sim.Buildings) if (b.Alive) count++;
        if (_buildings.InstanceCount != count)
        {
            _buildings.InstanceCount = count;
            _buildingBuffer = new float[count * 16];
        }
        if (count == 0) return;
        int o = 0;
        foreach (Building b in sim.Buildings)
        {
            if (!b.Alive) continue;
            float size = b.Size - 0.2f;
            float height = b.Built ? Mathf.Clamp(b.Size * 0.7f, 2f, 4f) : 0.8f;
            float health = b.Hp / (float)Mathf.Max(1, b.MaxHp);
            float[] f = _buildingBuffer;
            f[o + 0] = size; f[o + 1] = 0f; f[o + 2] = 0f; f[o + 3] = b.CellX + b.Size / 2f;
            f[o + 4] = 0f; f[o + 5] = height; f[o + 6] = 0f; f[o + 7] = height / 2f;
            f[o + 8] = 0f; f[o + 9] = 0f; f[o + 10] = size; f[o + 11] = b.CellY + b.Size / 2f;
            Color c = b.Built ? new Color(0.72f, 0.66f, 0.55f).Lerp(new Color(0.6f, 0.2f, 0.15f), 1f - health) : new Color(0.55f, 0.4f, 0.25f);
            f[o + 12] = c.R; f[o + 13] = c.G; f[o + 14] = c.B; f[o + 15] = 1f;
            o += 16;
        }
        RenderingServer.MultimeshSetBuffer(_buildings.GetRid(), _buildingBuffer);
    }

    /// <summary>Cases spéciales : un bloc coloré par case, haut ou plat selon le type. (Remplacé plus tard par des modèles.)</summary>
    private void RenderCells(Grid grid)
    {
        if (_cells == null)
        {
            var mesh = new BoxMesh { Size = Vector3.One };
            mesh.Material = new StandardMaterial3D { VertexColorUseAsAlbedo = true };
            _cells = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh };
            AddChild(new MultiMeshInstance3D { Multimesh = _cells });
        }
        int count = 0;
        for (int i = 0; i < grid.Cells.Length; i++) if (CellLook(grid, i, out _, out _)) count++;
        if (_cells.InstanceCount != count) { _cells.InstanceCount = count; _cellBuffer = new float[count * 16]; }
        int o = 0;
        for (int i = 0; i < grid.Cells.Length; i++)
        {
            if (!CellLook(grid, i, out float h, out Color c)) continue;
            float[] f = _cellBuffer;
            f[o + 0] = 1f; f[o + 1] = 0f; f[o + 2] = 0f; f[o + 3] = grid.CellX(i) + 0.5f;
            f[o + 4] = 0f; f[o + 5] = h; f[o + 6] = 0f; f[o + 7] = h / 2f;
            f[o + 8] = 0f; f[o + 9] = 0f; f[o + 10] = 1f; f[o + 11] = grid.CellY(i) + 0.5f;
            f[o + 12] = c.R; f[o + 13] = c.G; f[o + 14] = c.B; f[o + 15] = 1f;
            o += 16;
        }
        if (count > 0) RenderingServer.MultimeshSetBuffer(_cells.GetRid(), _cellBuffer);
    }

    private static bool CellLook(Grid grid, int i, out float height, out Color color)
    {
        height = 0.05f; color = Colors.White;
        switch (grid.Cells[i])
        {
            case CellType.Water: color = new Color(0.2f, 0.4f, 0.75f); return true;
            case CellType.Ford: color = new Color(0.45f, 0.62f, 0.8f); return true;
            case CellType.Moat: color = new Color(0.15f, 0.3f, 0.6f); return true;
            case CellType.Ditch: color = new Color(0.33f, 0.24f, 0.14f); return true;
            case CellType.Trap: height = 0.03f; color = new Color(0.3f, 0.24f, 0.16f); return true;
            case CellType.Bridge: height = 0.2f; color = new Color(0.55f, 0.4f, 0.22f); return true;
            case CellType.Drawbridge:
                height = grid.Open[i] ? 0.2f : 2.4f; color = new Color(0.5f, 0.35f, 0.18f); return true;
            case CellType.Gate:
                height = grid.Open[i] ? 0.9f : 2.3f;
                color = new Color(0.55f, 0.18f, 0.15f).Lerp(new Color(0.45f, 0.29f, 0.14f), grid.StructureHp[i] / (float)Mathf.Max(1, grid.StructureMax[i]));
                return true;
            case CellType.Stakes: height = 0.7f; color = new Color(0.52f, 0.37f, 0.2f); return true;
            case CellType.Site: height = 0.3f; color = new Color(0.95f, 0.85f, 0.4f); return true;
        }
        if (grid.Height[i] > 0 && grid.Cells[i] != CellType.Wall && grid.Cells[i] != CellType.Building)
        {
            height = 0.35f * grid.Height[i];
            color = new Color(0.47f, 0.55f, 0.3f).Darkened(0.08f * grid.Height[i]);
            return true;
        }
        return false;
    }

    /// <summary>Reconstruit l'affichage des murs et des ressources quand ils changent.</summary>
    public void Render(Simulation sim)
    {
        if (sim.Tick % 5 == 0 || _buildings == null) RenderBuildings(sim);
        if (sim.Grid.Version != _cellVersion || (sim.Tick % 10) == 0) { _cellVersion = sim.Grid.Version; RenderCells(sim.Grid); }
        Grid grid = sim.Grid;
        if (grid.Version != _resourceVersion)
        {
            _resourceVersion = grid.Version;
            RenderResources(grid);
        }
        if (grid.Version == _wallVersion && (sim.Tick % 10) != 0) return; // état des murs rafraîchi 2 fois par seconde
        _wallVersion = grid.Version;

        int count = 0;
        for (int i = 0; i < grid.Cells.Length; i++) if (grid.Cells[i] == CellType.Wall) count++;
        if (_walls.InstanceCount != count)
        {
            _walls.InstanceCount = count;
            _wallBuffer = new float[count * 16];
        }
        if (count == 0) return;

        int o = 0;
        for (int i = 0; i < grid.Cells.Length; i++)
        {
            if (grid.Cells[i] != CellType.Wall) continue;
            float health = grid.StructureHp[i] / (float)Mathf.Max(1, grid.StructureMax[i]);
            float[] b = _wallBuffer;
            b[o + 0] = 1f; b[o + 1] = 0f; b[o + 2] = 0f; b[o + 3] = grid.CellX(i) + 0.5f;
            b[o + 4] = 0f; b[o + 5] = 1f; b[o + 6] = 0f; b[o + 7] = 1.1f;
            b[o + 8] = 0f; b[o + 9] = 0f; b[o + 10] = 1f; b[o + 11] = grid.CellY(i) + 0.5f;
            // Pierre claire (ou bois pour une palissade) quand le mur est intact, rouge sombre quand il va céder.
            Color intact = grid.StructureMax[i] <= 600 ? new Color(0.6f, 0.43f, 0.25f) : (grid.StructureMax[i] >= 4000 ? new Color(0.85f, 0.83f, 0.78f) : new Color(0.78f, 0.74f, 0.66f));
            Color shade = new Color(0.55f, 0.18f, 0.15f).Lerp(intact, health);
            b[o + 12] = shade.R;
            b[o + 13] = shade.G;
            b[o + 14] = shade.B;
            b[o + 15] = 1f;
            o += 16;
        }
        RenderingServer.MultimeshSetBuffer(_walls.GetRid(), _wallBuffer);
    }

    private void RenderResources(Grid grid)
    {
        var lists = new List<int>[4];
        for (int r = 0; r < 4; r++) lists[r] = new List<int>();
        for (int i = 0; i < grid.Cells.Length; i++)
        {
            if (Grid.IsResourceType(grid.Cells[i])) lists[(int)Grid.ResourceKindOf(grid.Cells[i])].Add(i);
        }
        float[] heights = { 0.4f, 1.4f, 0.55f, 0.45f };
        for (int r = 0; r < 4; r++)
        {
            MultiMesh mm = _resources[r];
            List<int> cells = lists[r];
            mm.InstanceCount = cells.Count;
            for (int k = 0; k < cells.Count; k++)
            {
                int c = cells[k];
                float jitter = (c * 2654435761u % 1000) / 1000f; // variation fixe par case
                var basis = Basis.Identity.Rotated(Vector3.Up, jitter * 6.28f).Scaled(new Vector3(0.85f + jitter * 0.3f, 0.8f + jitter * 0.5f, 0.85f + jitter * 0.3f));
                mm.SetInstanceTransform(k, new Transform3D(basis, new Vector3(grid.CellX(c) + 0.5f, heights[r] * (0.8f + jitter * 0.5f), grid.CellY(c) + 0.5f)));
            }
        }
    }

    /// <summary>Affiche l'aperçu des murs qu'on est en train de tracer.</summary>
    public void SetGhost(Grid grid, List<int> cells)
    {
        _ghost.InstanceCount = cells.Count;
        for (int k = 0; k < cells.Count; k++)
        {
            int c = cells[k];
            _ghost.SetInstanceTransform(k, new Transform3D(Basis.Identity, new Vector3(grid.CellX(c) + 0.5f, 1.1f, grid.CellY(c) + 0.5f)));
        }
    }
}
