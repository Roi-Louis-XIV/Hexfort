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
    private MeshInstance3D _core;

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

    /// <summary>Reconstruit l'affichage des murs quand ils changent (construction ou destruction).</summary>
    public void Render(Simulation sim)
    {
        Grid grid = sim.Grid;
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
            float health = grid.StructureHp[i] / (float)Grid.WallMaxHp;
            float[] b = _wallBuffer;
            b[o + 0] = 1f; b[o + 1] = 0f; b[o + 2] = 0f; b[o + 3] = grid.CellX(i) + 0.5f;
            b[o + 4] = 0f; b[o + 5] = 1f; b[o + 6] = 0f; b[o + 7] = 1.1f;
            b[o + 8] = 0f; b[o + 9] = 0f; b[o + 10] = 1f; b[o + 11] = grid.CellY(i) + 0.5f;
            // Pierre claire quand le mur est intact, rouge sombre quand il va céder.
            b[o + 12] = Mathf.Lerp(0.55f, 0.78f, health);
            b[o + 13] = Mathf.Lerp(0.18f, 0.74f, health);
            b[o + 14] = Mathf.Lerp(0.15f, 0.66f, health);
            b[o + 15] = 1f;
            o += 16;
        }
        RenderingServer.MultimeshSetBuffer(_walls.GetRid(), _wallBuffer);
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
