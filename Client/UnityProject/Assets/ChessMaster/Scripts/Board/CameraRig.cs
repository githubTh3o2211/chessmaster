using ChessMaster.ChessCore;
using UnityEngine;

namespace ChessMaster.Client
{
    /// <summary>
    /// Orbit-Kamera, die das Brett immer in den freien Bereich neben der Oberflaeche einpasst
    /// (verschobene Projektion statt verkleinertem Viewport).
    /// </summary>
    public sealed class CameraRig : MonoBehaviour
    {
        private const float DefaultPitch = 52, NarrowPitch = 68, Fov = 30;
        private Camera _cam;
        private Transform _key;
        private Quaternion _keyBase;
        private float _keyYaw, _orbitTime;
        private float _yaw, _pitch = DefaultPitch, _zoom = 1, _yawNow, _pitchNow = DefaultPitch, _zoomNow = 1;
        private Vector4 _insets, _insetsNow; // links, rechts, oben, unten in Pixeln
        private float _flatNow;
        private bool _flat, _orbit, _placed, _tilted;
        private Side _side;

        public Camera Camera { get { return _cam; } }

        /// <summary>Das Hauptlicht folgt der Spielerseite; sonst blendeten die Figuren von Schwarz im Gegenlicht.</summary>
        public void Init(Camera cam, Light key) { _cam = cam; _cam.fieldOfView = Fov; _key = key.transform; _keyBase = _key.rotation; }

        public void SetInsets(float left, float right, float top, float bottom)
        {
            _insets = new Vector4(left, right, top, bottom);
            if (!_placed) { _placed = true; Snap(); } // beim Programmstart nicht hineinfahren
        }
        public void SetFlat(bool flat) { _flat = flat; }
        /// <summary>Langsame Kamerafahrt im Hauptmenue.</summary>
        public void SetOrbit(bool orbit) { if (_orbit && !orbit) ResetView(); _orbit = orbit; if (orbit) { _pitch = 36; _tilted = true; _orbitTime = 0; } }
        public void SetSide(Side side) { _side = side; ResetView(); }
        public void ResetView() { _yaw = Mathf.Round(_yaw / 360f) * 360f + (_side == Side.White ? 0 : 180); _tilted = false; _zoom = 1; }

        public void Rotate(Vector2 delta)
        {
            if (_flat) return;
            _yaw += delta.x * .25f;
            _tilted = true;
            _pitch = Mathf.Clamp(_pitch - delta.y * .2f, 22, 86);
        }

        public void Zoom(float factor) { _zoom = Mathf.Clamp(_zoom * factor, .55f, 1.6f); }

        public void Snap() { Step(1000); }
        private void LateUpdate() { Step(Mathf.Min(Time.unscaledDeltaTime, .05f)); }

        private void Step(float dt)
        {
            if (_cam == null || Screen.width < 2 || Screen.height < 2) return;
            if (_orbit) { _orbitTime += Mathf.Min(dt, .05f); _yaw = Mathf.Round(_yaw / 360f) * 360f - 28 * Mathf.Sin(_orbitTime * .15f + .5f); }
            float k = 1 - Mathf.Exp(-7 * dt);
            if (!_tilted)
            {
                // Im schmalen Bereich (Hochformat) steiler blicken: groessere Felder, weniger Verdeckung durch vordere Figuren.
                float free = (Screen.width - _insets.x - _insets.y) / Mathf.Max(1, Screen.height - _insets.z - _insets.w);
                _pitch = Mathf.Lerp(NarrowPitch, DefaultPitch, Mathf.InverseLerp(.7f, 1.05f, free));
            }
            float yawGoal = _flat ? Mathf.Round((_yaw - (_side == Side.White ? 0 : 180)) / 360f) * 360f + (_side == Side.White ? 0 : 180) : _yaw;
            _yawNow = Mathf.Lerp(_yawNow, yawGoal, k);
            _pitchNow = Mathf.Lerp(_pitchNow, _flat ? 90 : _pitch, k);
            _zoomNow = Mathf.Lerp(_zoomNow, _flat ? Mathf.Min(_zoom, 1.2f) : _zoom, k);
            _insetsNow = Vector4.Lerp(_insetsNow, _insets, k);
            _flatNow = Mathf.Lerp(_flatNow, _flat ? 1 : 0, k);
            // Fuer die 2D-Ansicht wird die Brennweite stark erhoeht; das vermeidet einen Sprung zur Orthografie.
            float fov = Mathf.Lerp(Fov, 4f, _flatNow);

            float w = Screen.width, h = Screen.height;
            float fw = Mathf.Max(.1f, 1 - (_insetsNow.x + _insetsNow.y) / w), fh = Mathf.Max(.1f, 1 - (_insetsNow.z + _insetsNow.w) / h);
            var center = new Vector2((_insetsNow.x - _insetsNow.y) / w, (_insetsNow.w - _insetsNow.z) / h);
            var rotation = Quaternion.Euler(_pitchNow, _yawNow, 0);
            float tan = Mathf.Tan(fov * .5f * Mathf.Deg2Rad), aspect = w / h;

            float near = 5, far = 400;
            Rect box = default(Rect);
            for (int i = 0; i < 28; i++)
            {
                float d = (near + far) * .5f;
                box = Project(rotation, d, tan, aspect);
                if (box.width <= 2 * fw * .96f && box.height <= 2 * fh * .96f) far = d; else near = d;
            }
            box = Project(rotation, far, tan, aspect);
            float distance = far * _zoomNow;
            transform.rotation = rotation;
            _keyYaw = Mathf.Lerp(_keyYaw, _side == Side.White ? 0 : 180, k);
            _key.rotation = Quaternion.Euler(0, _keyYaw, 0) * _keyBase;
            transform.position = rotation * new Vector3(0, 0, -distance);
            _cam.fieldOfView = fov;
            _cam.nearClipPlane = Mathf.Max(.3f, distance - 22);
            _cam.farClipPlane = distance + 40;
            _cam.ResetProjectionMatrix();
            var p = _cam.projectionMatrix;
            p.m02 -= center.x - box.center.x / _zoomNow;
            p.m12 -= center.y - box.center.y / _zoomNow;
            _cam.projectionMatrix = p;
        }

        /// <summary>Umschliessendes Rechteck von Brett und Figuren in normalisierten Geraetekoordinaten.</summary>
        private Rect Project(Quaternion rotation, float distance, float tan, float aspect)
        {
            var inverse = Quaternion.Inverse(rotation);
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            float top = _flat ? 0 : 1.1f;
            for (int i = 0; i < 8; i++)
            {
                float e = (i & 4) != 0 ? 4f : 4.66f;
                var c = inverse * new Vector3((i & 1) != 0 ? e : -e, (i & 4) != 0 ? top : 0, (i & 2) != 0 ? e : -e);
                float z = Mathf.Max(.1f, c.z + distance);
                float x = c.x / (z * tan * aspect), y = c.y / (z * tan);
                x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y);
            }
            return Rect.MinMaxRect(x0, y0, x1, y1);
        }
    }
}
