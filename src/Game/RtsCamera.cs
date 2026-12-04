using Godot;

namespace Hexfort.Game;

/// <summary>
/// Caméra de jeu de stratégie : déplacement au clavier, zoom à la molette vers le curseur, rotation.
/// Comme dans R.U.S.E., on peut dézoomer jusqu'à voir toute la carte carrée : la caméra se redresse
/// et, au-delà d'une distance, le jeu passe en vue stratégique (pions au lieu des unités).
/// Les touches sont lues par position physique : ZQSD sur clavier AZERTY = WASD sur QWERTY.
/// </summary>
public partial class RtsCamera : Node3D
{
    private const float MinDistance = 12f;
    private const float PitchNear = 55f;   // inclinaison de près
    private const float PitchFar = 78f;    // presque à la verticale quand on voit toute la carte
    private float _mapSizeMeters = 256f;
    private float _maxDistance = 340f;
    private float _strategicDistance = 150f;

    /// <summary>Taille de la carte et distance de la vue stratégique (données de la partie).</summary>
    public void Configure(float mapSizeMeters, float strategicDistance)
    {
        _mapSizeMeters = mapSizeMeters;
        _maxDistance = Mathf.Max(200f, mapSizeMeters * 1.25f);
        _strategicDistance = strategicDistance;
        Apply();
    }

    /// <summary>Vrai quand on est assez loin pour afficher la vue stratégique.</summary>
    public bool Strategic => _distance >= _strategicDistance;
    public float Distance => _distance;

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
        // Touches modifiables dans Options ; les flèches marchent toujours.
        if (Raccourcis.Enfoncee("camera_haut") || Input.IsKeyPressed(Key.Up)) move.Z -= 1f;
        if (Raccourcis.Enfoncee("camera_bas") || Input.IsKeyPressed(Key.Down)) move.Z += 1f;
        if (Raccourcis.Enfoncee("camera_gauche") || Input.IsKeyPressed(Key.Left)) move.X -= 1f;
        if (Raccourcis.Enfoncee("camera_droite") || Input.IsKeyPressed(Key.Right)) move.X += 1f;

        if (move != Vector3.Zero)
        {
            move = move.Normalized().Rotated(Vector3.Up, Mathf.DegToRad(_yawDegrees));
            _pivot += move * (_distance * 0.9f * dt);
            _pivot.X = Mathf.Clamp(_pivot.X, 0f, _mapSizeMeters);
            _pivot.Z = Mathf.Clamp(_pivot.Z, 0f, _mapSizeMeters);
        }

        // Rotation : Q/E en QWERTY, A/E en AZERTY.
        if (Raccourcis.Enfoncee("rotation_gauche")) _yawDegrees += 70f * dt;
        if (Raccourcis.Enfoncee("rotation_droite")) _yawDegrees -= 70f * dt;

        Apply();
    }

    /// <summary>Zoom ; en se rapprochant, la caméra glisse vers le point visé par la souris.</summary>
    public void Zoom(float factor, Vector2? towardScreen = null)
    {
        float before = _distance;
        _distance = Mathf.Clamp(_distance * factor, MinDistance, _maxDistance);
        if (towardScreen.HasValue && _distance < before && ScreenToGround(towardScreen.Value, out Vector3 hit))
        {
            float t = 1f - _distance / before;
            _pivot = _pivot.Lerp(new Vector3(hit.X, 0f, hit.Z), t);
            _pivot.X = Mathf.Clamp(_pivot.X, 0f, _mapSizeMeters);
            _pivot.Z = Mathf.Clamp(_pivot.Z, 0f, _mapSizeMeters);
        }
        // En dézoomant fort, on recentre doucement sur la carte pour finir par la voir en entier.
        if (_distance > before && _distance > _strategicDistance)
        {
            float t = Mathf.Clamp((_distance - _strategicDistance) / Mathf.Max(1f, _maxDistance - _strategicDistance), 0f, 1f) * 0.25f;
            _pivot = _pivot.Lerp(new Vector3(_mapSizeMeters / 2f, 0f, _mapSizeMeters / 2f), t);
        }
        Apply();
    }

    private void Apply()
    {
        if (Camera == null || !Camera.IsInsideTree()) return;
        float far = Mathf.Clamp((_distance - 60f) / Mathf.Max(1f, _maxDistance - 60f), 0f, 1f);
        float pitch = Mathf.DegToRad(Mathf.Lerp(PitchNear, PitchFar, far));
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
