using System.Collections.Generic;
using Godot;
using Hexfort.Sim;

namespace Hexfort.Game;

/// <summary>
/// Affiche toutes les unités avec un MultiMesh par type : des dizaines de milliers d'instances en quelques appels de rendu.
/// Les positions sont interpolées entre deux ticks de simulation pour un mouvement fluide à 60 images par seconde.
/// Pour passer à des modèles low-poly plus tard, il suffira de changer les Mesh ici (catalogue visuel).
/// </summary>
public partial class UnitRenderer : Node3D
{
    private sealed class Layer
    {
        public MultiMesh Mesh;
        public float[] Buffer = new float[0];
        public int Capacity;
        public int Count;
        public float Height;
    }

    private struct Arrow
    {
        public Vector3 From;
        public Vector3 To;
        public double Born;
    }

    private const double ArrowFlightSeconds = 0.45;
    private const int MaxArrows = 6000;

    private Layer[] _layers;
    private Layer _selection;
    private readonly float[] _yaw = new float[Simulation.MaxUnits];
    private readonly List<Arrow> _arrows = new List<Arrow>();
    private ImmediateMesh _arrowMesh;

    public override void _Ready()
    {
        var blue = new Color(0.18f, 0.43f, 0.84f);
        var lightBlue = new Color(0.36f, 0.56f, 0.94f);
        var black = new Color(0.07f, 0.07f, 0.08f);

        _layers = new Layer[UnitDefs.Count];
        _layers[(int)UnitKind.ManAtArms] = CreateLayer(new BoxMesh { Size = new Vector3(0.7f, 1.0f, 0.5f) }, blue, 0.5f, false);
        _layers[(int)UnitKind.Archer] = CreateLayer(new CylinderMesh { TopRadius = 0f, BottomRadius = 0.4f, Height = 1.2f, RadialSegments = 4, Rings = 1 }, lightBlue, 0.6f, false);
        _layers[(int)UnitKind.Goblin] = CreateLayer(new CylinderMesh { TopRadius = 0f, BottomRadius = 0.38f, Height = 0.8f, RadialSegments = 3, Rings = 1 }, black, 0.4f, false);
        _layers[(int)UnitKind.Orc] = CreateLayer(new BoxMesh { Size = new Vector3(1.0f, 1.2f, 1.0f) }, black, 0.6f, false);
        _layers[(int)UnitKind.Troll] = CreateLayer(new BoxMesh { Size = new Vector3(2.4f, 3.2f, 2.4f) }, new Color(0.05f, 0.05f, 0.05f), 1.6f, false);
        _layers[(int)UnitKind.Peasant] = CreateLayer(new CylinderMesh { TopRadius = 0.25f, BottomRadius = 0.32f, Height = 0.9f, RadialSegments = 6, Rings = 1 }, new Color(0.86f, 0.74f, 0.48f), 0.45f, false);
        // Tous les autres types (chargés depuis data/) : une forme simple par catégorie, à la taille de l'unité.
        for (int k = 6; k < UnitDefs.Count; k++) _layers[k] = CreateDefaultLayer(UnitDefs.All[k]);
        _selection = CreateLayer(new CylinderMesh { TopRadius = 0.55f, BottomRadius = 0.55f, Height = 0.04f, RadialSegments = 12, Rings = 1 }, new Color(0.45f, 1f, 0.35f), 0.03f, true);

        _arrowMesh = new ImmediateMesh();
        var arrowMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.92f, 0.6f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        AddChild(new MeshInstance3D { Mesh = _arrowMesh, MaterialOverride = arrowMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    private Layer CreateDefaultLayer(UnitDef def)
    {
        float r = Mathf.Max(0.25f, def.RadiusMm / 1000f);
        switch (def.Category)
        {
            case "infanterie":
                return CreateLayer(new BoxMesh { Size = new Vector3(r * 1.7f, 1.0f, r * 1.25f) }, new Color(0.18f, 0.43f, 0.84f), 0.5f, false);
            case "tireurs":
                return CreateLayer(new CylinderMesh { TopRadius = 0f, BottomRadius = r, Height = 1.2f, RadialSegments = 4, Rings = 1 }, new Color(0.36f, 0.56f, 0.94f), 0.6f, false);
            case "cavalerie":
                return CreateLayer(new CylinderMesh { TopRadius = 0f, BottomRadius = r * 1.2f, Height = 1.6f, RadialSegments = 4, Rings = 1 }, new Color(0.12f, 0.3f, 0.7f), 0.8f, false);
            case "siege":
                return CreateLayer(new BoxMesh { Size = new Vector3(r * 2f, r * 1.4f, r * 2.4f) }, new Color(0.45f, 0.32f, 0.2f), r * 0.7f, false);
            case "soutien":
                return CreateLayer(new CylinderMesh { TopRadius = r * 0.7f, BottomRadius = r, Height = 0.9f, RadialSegments = 6, Rings = 1 }, new Color(0.86f, 0.74f, 0.48f), 0.45f, false);
            default: // la horde : noire, à sa taille
                return CreateLayer(new BoxMesh { Size = new Vector3(r * 2f, r * 2.6f, r * 2f) }, new Color(0.06f, 0.06f, 0.07f), r * 1.3f, false);
        }
    }

    private Layer CreateLayer(PrimitiveMesh mesh, Color color, float height, bool unshaded)
    {
        var material = new StandardMaterial3D { AlbedoColor = color };
        if (unshaded) material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
        mesh.Material = material;

        var multiMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = mesh,
        };
        var instance = new MultiMeshInstance3D { Multimesh = multiMesh };
        instance.CastShadow = unshaded ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On;
        AddChild(instance);
        return new Layer { Mesh = multiMesh, Height = height };
    }

    /// <summary>Enregistre les tirs du dernier tick pour animer les flèches.</summary>
    public void AddShots(List<Shot> shots, double now)
    {
        foreach (Shot s in shots)
        {
            if (_arrows.Count >= MaxArrows) break;
            _arrows.Add(new Arrow
            {
                From = new Vector3(s.FromX / 1000f, 1.2f, s.FromY / 1000f),
                To = new Vector3(s.ToX / 1000f, 0.6f, s.ToY / 1000f),
                Born = now,
            });
        }
    }

    public void Render(Simulation sim, float alpha, List<int> selected, List<int> selectedGen, double now)
    {
        foreach (Layer layer in _layers) layer.Count = 0;
        _selection.Count = 0;

        for (int i = 0; i < sim.HighWater; i++)
        {
            if (!sim.Alive[i]) continue;
            int dx = sim.X[i] - sim.PrevX[i];
            int dz = sim.Y[i] - sim.PrevY[i];
            if (dx != 0 || dz != 0) _yaw[i] = Mathf.Atan2((float)dx, (float)dz);
            float x = (sim.PrevX[i] + dx * alpha) / 1000f;
            float z = (sim.PrevY[i] + dz * alpha) / 1000f;
            Layer layer = _layers[sim.Kind[i]];
            // Unités postées : en haut de la tour. Collines : légèrement surélevées.
            float y = layer.Height + (sim.Posted[i] ? 3f : 0.35f * sim.Grid.Height[sim.Grid.CellIndexAtMm(sim.X[i], sim.Y[i])]);
            Write(layer, x, y, z, _yaw[i]);
        }

        for (int k = 0; k < selected.Count; k++)
        {
            int i = selected[k];
            if (!sim.IsValidPlayerUnit(i, selectedGen[k])) continue;
            float x = (sim.PrevX[i] + (sim.X[i] - sim.PrevX[i]) * alpha) / 1000f;
            float z = (sim.PrevY[i] + (sim.Y[i] - sim.PrevY[i]) * alpha) / 1000f;
            Write(_selection, x, _selection.Height, z, 0f);
        }

        foreach (Layer layer in _layers) Commit(layer);
        Commit(_selection);
        RenderArrows(now);
    }

    private static void Write(Layer layer, float x, float y, float z, float yaw)
    {
        if (layer.Count >= layer.Capacity)
        {
            int capacity = Mathf.Max(1024, layer.Capacity * 2);
            System.Array.Resize(ref layer.Buffer, capacity * 12);
            layer.Capacity = capacity;
            layer.Mesh.InstanceCount = capacity;
        }
        float c = Mathf.Cos(yaw);
        float s = Mathf.Sin(yaw);
        int o = layer.Count * 12;
        float[] b = layer.Buffer;
        // Matrice 3x4 ligne par ligne : rotation autour de Y puis translation.
        b[o + 0] = c;  b[o + 1] = 0f; b[o + 2] = s;  b[o + 3] = x;
        b[o + 4] = 0f; b[o + 5] = 1f; b[o + 6] = 0f; b[o + 7] = y;
        b[o + 8] = -s; b[o + 9] = 0f; b[o + 10] = c; b[o + 11] = z;
        layer.Count++;
    }

    private static void Commit(Layer layer)
    {
        if (layer.Capacity == 0) return;
        RenderingServer.MultimeshSetBuffer(layer.Mesh.GetRid(), layer.Buffer);
        layer.Mesh.VisibleInstanceCount = layer.Count;
    }

    private void RenderArrows(double now)
    {
        _arrowMesh.ClearSurfaces();
        int write = 0;
        for (int k = 0; k < _arrows.Count; k++)
        {
            if (now - _arrows[k].Born < ArrowFlightSeconds) _arrows[write++] = _arrows[k];
        }
        _arrows.RemoveRange(write, _arrows.Count - write);
        if (_arrows.Count == 0) return;

        _arrowMesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        foreach (Arrow a in _arrows)
        {
            float t = (float)((now - a.Born) / ArrowFlightSeconds);
            float t0 = Mathf.Max(0f, t - 0.12f);
            _arrowMesh.SurfaceAddVertex(ArcPoint(a, t0));
            _arrowMesh.SurfaceAddVertex(ArcPoint(a, t));
        }
        _arrowMesh.SurfaceEnd();
    }

    private static Vector3 ArcPoint(Arrow a, float t)
    {
        Vector3 p = a.From.Lerp(a.To, t);
        float distance = a.From.DistanceTo(a.To);
        p.Y += Mathf.Sin(t * Mathf.Pi) * distance * 0.25f;
        return p;
    }
}
