using Godot;

namespace Hexfort.Game;

/// <summary>
/// Caméra de jeu de stratégie : déplacement au clavier, zoom à la molette, rotation.
/// Les touches sont lues par position physique : ZQSD sur clavier AZERTY = WASD sur QWERTY.
/// </summary>
public partial class RtsCamera : Node3D
{
    private const float MinDistance = 12f;
    private const float MaxDistance = 340f;
    private const float PitchDegrees = 55f;
    private const float MapSizeMeters = 256f;

    public Camera3D Camera { get; private set; }

    private Vector3 _pivot = new Vector3(128f, 0f, 128f);
    private float _distance = 80f;
    private float _yawDegrees;

    public void SetPivot(Vector3 pivot) => _pivot = pivot;

    public override void _Ready()
    {
        Camera = new Camera3D { Fov = 50f, Near = 0.5f, Far = 3000f };
        AddChild(Camera);
        Camera.Current = true;
        Apply();
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        Vector3 move = Vector3.Zero;
        if (Input.IsPhysicalKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) move.Z -= 1f;
        if (Input.IsPhysicalKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) move.Z += 1f;
        if (Input.IsPhysicalKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) move.X -= 1f;
        if (Input.IsPhysicalKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) move.X += 1f;

        if (move != Vector3.Zero)
        {
            move = move.Normalized().Rotated(Vector3.Up, Mathf.DegToRad(_yawDegrees));
            _pivot += move * (_distance * 0.9f * dt);
            _pivot.X = Mathf.Clamp(_pivot.X, 0f, MapSizeMeters);
            _pivot.Z = Mathf.Clamp(_pivot.Z, 0f, MapSizeMeters);
        }

        // Rotation : Q/E en QWERTY, A/E en AZERTY.
        if (Input.IsPhysicalKeyPressed(Key.Q)) _yawDegrees += 70f * dt;
        if (Input.IsPhysicalKeyPressed(Key.E)) _yawDegrees -= 70f * dt;

        Apply();
    }

    public void Zoom(float factor)
    {
        _distance = Mathf.Clamp(_distance * factor, MinDistance, MaxDistance);
        Apply();
    }

    private void Apply()
    {
        if (Camera == null || !Camera.IsInsideTree()) return;
        float pitch = Mathf.DegToRad(PitchDegrees);
        Vector3 offset = new Vector3(0f, Mathf.Sin(pitch), Mathf.Cos(pitch)) * _distance;
        offset = offset.Rotated(Vector3.Up, Mathf.DegToRad(_yawDegrees));
        Camera.LookAtFromPosition(_pivot + offset, _pivot, Vector3.Up);
    }

    /// <summary>Point du sol (y = 0) sous une position de l'écran.</summary>
    public bool ScreenToGround(Vector2 screenPos, out Vector3 hit)
    {
        hit = Vector3.Zero;
        Vector3 from = Camera.ProjectRayOrigin(screenPos);
        Vector3 dir = Camera.ProjectRayNormal(screenPos);
        if (Mathf.Abs(dir.Y) < 1e-5f) return false;
        float t = -from.Y / dir.Y;
        if (t < 0f) return false;
        hit = from + dir * t;
        return true;
    }
}
