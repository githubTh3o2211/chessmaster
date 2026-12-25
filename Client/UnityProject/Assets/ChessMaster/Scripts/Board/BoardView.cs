using System;
using System.Collections;
using System.Collections.Generic;
using ChessMaster.ChessCore;
using UnityEngine;
using UnityEngine.Rendering;

namespace ChessMaster.Client
{
    /// <summary>
    /// Darstellung von Brett und Figuren. Enthaelt keine Regeln: Alle Zuege kommen als fertige MoveRecords aus ChessCore.
    /// </summary>
    public sealed class BoardView : MonoBehaviour
    {
        private sealed class PieceView
        {
            public Transform Root;
            public MeshRenderer Body, Flat;
            public MeshFilter Mesh;
            public Piece Piece;
            public int Square;
        }

        private GameAssets _assets;
        private GameAssets.Theme _theme;
        private GameAssets.PieceSet _set;
        private readonly PieceView[] _at = new PieceView[64];
        private readonly List<PieceView> _all = new List<PieceView>();
        private readonly Stack<GameObject> _markPool = new Stack<GameObject>();
        private readonly List<GameObject> _selectionMarks = new List<GameObject>(), _lastMarks = new List<GameObject>(), _hintMarks = new List<GameObject>();
        private GameObject _checkMark, _coordinates;
        private MeshRenderer _light, _dark, _frame, _inlay, _ground, _coordinateRenderer;
        private Mesh _tile;
        private Light _key;
        private Camera _camera;
        private bool _flat;
        private Side _viewSide;
        private PieceView _dragged;
        private int _running;

        public float Speed = 1f;
        public bool Animating { get { return _running > 0; } }

        public static Vector3 ToWorld(int square, float y = 0) { return new Vector3(Square.File(square) - 3.5f, y, Square.Rank(square) - 3.5f); }

        public void Init(GameAssets assets, Camera cam, Light key)
        {
            _assets = assets; _camera = cam; _key = key;
            _tile = BoardMeshes.Tile();
            _light = Part("Helle Felder", BoardMeshes.Squares(true));
            _dark = Part("Dunkle Felder", BoardMeshes.Squares(false));
            _frame = Part("Rahmen", BoardMeshes.Frame());
            _inlay = Part("Einlage", BoardMeshes.Inlay());
            _ground = Part("Tisch", BoardMeshes.Ground(17f));
            _ground.transform.localPosition = new Vector3(0, -.36f, 0);
            _ground.shadowCastingMode = ShadowCastingMode.Off;
            _coordinateRenderer = Part("Koordinaten", BoardMeshes.Coordinates());
            _coordinateRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _coordinates = _coordinateRenderer.gameObject;
        }

        private MeshRenderer Part(string name, Mesh mesh)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            return go.AddComponent<MeshRenderer>();
        }

        // ---------- Aussehen ----------

        public void ApplyTheme(GameAssets.Theme theme, string pieceSet, bool coordinates)
        {
            _theme = theme;
            _set = _assets.FindSet(pieceSet == "auto" ? theme.DefaultPieceSet : pieceSet);
            _light.sharedMaterial = theme.Light; _dark.sharedMaterial = theme.Dark; _frame.sharedMaterial = theme.Frame;
            _inlay.sharedMaterial = theme.Inlay; _ground.sharedMaterial = theme.Ground; _coordinateRenderer.sharedMaterial = theme.Coordinates;
            _coordinates.SetActive(coordinates);
            _camera.backgroundColor = theme.Background;
            _key.color = theme.KeyLight; _key.intensity = theme.KeyIntensity;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = theme.Sky; RenderSettings.ambientEquatorColor = theme.Equator; RenderSettings.ambientGroundColor = theme.GroundAmbient;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = _assets.Reflection;
            RenderSettings.reflectionIntensity = theme.Reflection;
            foreach (var p in _all) Dress(p);
        }

        public void SetFlat(bool flat) { _flat = flat; foreach (var p in _all) Dress(p); }

        public void SetViewSide(Side side) { _viewSide = side; foreach (var p in _all) Dress(p); }

        private void Dress(PieceView p)
        {
            int k = (int)p.Piece.Kind - 1;
            bool white = p.Piece.Side == Side.White;
            p.Mesh.sharedMesh = _set.Meshes[k];
            p.Body.sharedMaterial = white ? _theme.WhitePiece : _theme.BlackPiece;
            p.Body.enabled = !_flat;
            p.Flat.enabled = _flat;
            var block = new MaterialPropertyBlock();
            block.SetTexture("_BaseMap", _assets.IconOf(p.Piece));
            p.Flat.SetPropertyBlock(block);
            p.Flat.transform.localRotation = Quaternion.Euler(0, _viewSide == Side.White ? 0 : 180, 0);
            // Springer leicht seitlich stellen, damit ihr Profil aus beiden Blickrichtungen erkennbar bleibt.
            p.Body.transform.localRotation = Quaternion.Euler(0, (white ? 0 : 180) + (p.Piece.Kind == PieceKind.Knight ? -42 : 0), 0);
        }

        // ---------- Stellung ----------

        public void SetPosition(ChessGame game)
        {
            StopAllCoroutines();
            _running = 0; _dragged = null;
            foreach (var p in _all) Destroy(p.Root.gameObject);
            _all.Clear();
            for (int sq = 0; sq < 64; sq++) { _at[sq] = null; if (!game[sq].IsEmpty) Spawn(game[sq], sq); }
            ClearSelection(); ShowHint(null); ShowState(game);
        }

        /// <summary>Markiert letzten Zug und Schach.</summary>
        public void ShowState(ChessGame game)
        {
            Recycle(_lastMarks);
            var last = game.LastMove;
            if (last != null)
            {
                _lastMarks.Add(Mark(_assets.SquareMark, last.Move.From, _theme.LastMove, .004f));
                _lastMarks.Add(Mark(_assets.SquareMark, last.Move.To, _theme.LastMove, .004f));
            }
            if (_checkMark != null) { Release(_checkMark); _checkMark = null; }
            if (game.InCheck) _checkMark = Mark(_assets.Glow, game.Position.KingSquare(game.SideToMove), new Color(.92f, .16f, .10f, .95f), .008f, 1.25f);
        }

        private PieceView Spawn(Piece piece, int square)
        {
            var root = new GameObject(piece.Side + " " + piece.Kind).transform;
            root.SetParent(transform, false);
            root.localPosition = ToWorld(square);
            var body = new GameObject("3D"); body.transform.SetParent(root, false);
            var flat = new GameObject("2D"); flat.transform.SetParent(root, false);
            flat.transform.localPosition = new Vector3(0, .02f, 0);
            flat.transform.localScale = Vector3.one * .94f;
            flat.AddComponent<MeshFilter>().sharedMesh = _tile;
            var p = new PieceView
            {
                Root = root, Piece = piece, Square = square,
                Mesh = body.AddComponent<MeshFilter>(), Body = body.AddComponent<MeshRenderer>(), Flat = flat.AddComponent<MeshRenderer>()
            };
            p.Flat.sharedMaterial = _assets.Icon2D;
            p.Flat.shadowCastingMode = ShadowCastingMode.Off;
            Dress(p);
            _all.Add(p);
            _at[square] = p;
            return p;
        }

        // ---------- Zuege ----------

        /// <summary>Spielt einen bereits ausgefuehrten Zug auf dem Brett ab.</summary>
        public void PlayMove(MoveRecord r, ChessGame after, bool instant, Action<string> sound)
        {
            var piece = _at[r.Move.From];
            if (piece == null) { SetPosition(after); return; }
            PieceView captured = r.CapturedSquare >= 0 ? _at[r.CapturedSquare] : null;
            if (captured != null) _at[r.CapturedSquare] = null;
            _at[r.Move.From] = null;
            _at[r.Move.To] = piece;
            piece.Square = r.Move.To;
            PieceView rook = null;
            if (r.IsCastle) { rook = _at[r.RookFrom]; _at[r.RookFrom] = null; _at[r.RookTo] = rook; rook.Square = r.RookTo; }
            ClearSelection(); ShowHint(null); ShowState(after);
            StartCoroutine(MoveRoutine(r, piece, captured, rook, instant, sound));
        }

        private IEnumerator MoveRoutine(MoveRecord r, PieceView piece, PieceView captured, PieceView rook, bool instant, Action<string> sound)
        {
            _running++;
            Vector3 from = piece.Root.localPosition, to = ToWorld(r.Move.To);
            float distance = Vector3.Distance(from, to);
            float duration = instant ? .10f : Mathf.Lerp(.24f, .42f, distance / 8f);
            // Springer und schlagende Figuren heben ab, alle anderen gleiten.
            float lift = instant || _flat ? 0 : piece.Piece.Kind == PieceKind.Knight ? .95f : captured != null ? .45f : .10f;
            if (rook != null) StartCoroutine(Slide(rook, ToWorld(r.RookTo), duration * 1.15f, _flat ? 0 : .8f));
            bool removed = false;
            for (float t = 0; t < 1; )
            {
                t = Mathf.Min(1, t + Time.unscaledDeltaTime * Speed / duration);
                float e = t * t * (3 - 2 * t);
                var pos = Vector3.Lerp(from, to, e);
                pos.y = Mathf.Lerp(from.y, 0, e) + Mathf.Sin(e * Mathf.PI) * lift;
                piece.Root.localPosition = pos;
                if (captured != null && !removed && t > .62f) { removed = true; StartCoroutine(Vanish(captured, to - from)); }
                yield return null;
            }
            piece.Root.localPosition = to;
            if (r.Move.Promotion != PieceKind.None)
            {
                piece.Piece = new Piece(piece.Piece.Side, r.Move.Promotion);
                Dress(piece);
                StartCoroutine(Pop(piece.Root));
            }
            sound?.Invoke(r.IsCheck && !r.IsMate ? "check" : r.Move.Promotion != PieceKind.None ? "promote" : captured != null ? "capture" : r.IsCastle ? "castle" : "move");
            _running--;
        }

        private IEnumerator Slide(PieceView p, Vector3 to, float duration, float lift)
        {
            var from = p.Root.localPosition;
            for (float t = 0; t < 1; )
            {
                t = Mathf.Min(1, t + Time.unscaledDeltaTime * Speed / duration);
                float e = t * t * (3 - 2 * t);
                p.Root.localPosition = Vector3.Lerp(from, to, e) + Vector3.up * Mathf.Sin(e * Mathf.PI) * lift;
                yield return null;
            }
        }

        private IEnumerator Vanish(PieceView p, Vector3 direction)
        {
            _all.Remove(p);
            var start = p.Root.localPosition;
            var push = _flat ? Vector3.zero : new Vector3(direction.x, 0, direction.z).normalized * .35f;
            var axis = Vector3.Cross(Vector3.up, direction.normalized);
            for (float t = 0; t < 1; )
            {
                t = Mathf.Min(1, t + Time.unscaledDeltaTime * Speed / .22f);
                p.Root.localPosition = start + push * t;
                if (!_flat) p.Root.localRotation = Quaternion.AngleAxis(55 * t, axis);
                p.Root.localScale = Vector3.one * (1 - t * t);
                yield return null;
            }
            Destroy(p.Root.gameObject);
        }

        private static IEnumerator Pop(Transform t)
        {
            for (float k = 0; k < 1 && t != null; )
            {
                k = Mathf.Min(1, k + Time.unscaledDeltaTime / .35f);
                t.localScale = Vector3.one * (1 + .22f * Mathf.Sin(k * Mathf.PI) * (1 - k * .4f));
                yield return null;
            }
        }

        /// <summary>Matt: Der Koenig faellt. Remis: Beide Koenige neigen sich kurz.</summary>
        public void PlayEnding(ChessGame game, string result)
        {
            if (result == "1/2-1/2")
            {
                foreach (var side in new[] { Side.White, Side.Black }) { var k = _at[game.Position.KingSquare(side)]; if (k != null) StartCoroutine(Bow(k)); }
                return;
            }
            if (result == "*") return;
            var loser = _at[game.Position.KingSquare(result == "1-0" ? Side.Black : Side.White)];
            if (loser != null) StartCoroutine(Topple(loser));
        }

        private IEnumerator Topple(PieceView king)
        {
            while (_running > 0) yield return null;
            yield return new WaitForSecondsRealtime(.35f);
            if (king.Root == null) yield break;
            if (_flat) { for (float t = 0; t < 1 && king.Root != null; t += Time.unscaledDeltaTime / .5f) { king.Root.localRotation = Quaternion.Euler(0, 90 * t * t, 0); yield return null; } yield break; }
            // Kippen um die Fusskante mit zweimaligem Nachfedern.
            float angle = 2, velocity = 25;
            var home = king.Root.localPosition;
            for (float time = 0; time < 1.8f && king.Root != null; time += Time.unscaledDeltaTime)
            {
                float dt = Mathf.Min(Time.unscaledDeltaTime, .03f);
                velocity += 620 * Mathf.Sin(angle * Mathf.Deg2Rad) * dt + 30 * dt;
                angle += velocity * dt;
                if (angle > 84) { angle = 84; velocity = -velocity * .28f; if (Mathf.Abs(velocity) < 14) velocity = 0; }
                float s = king.Piece.Side == Side.White ? 1 : -1;
                king.Root.localRotation = Quaternion.Euler(0, 0, -angle * s);
                king.Root.localPosition = home + new Vector3(0, Mathf.Sin(angle * Mathf.Deg2Rad) * .33f, 0);
                yield return null;
            }
        }

        private IEnumerator Bow(PieceView king)
        {
            while (_running > 0) yield return null;
            for (float t = 0; t < 1 && king.Root != null; t += Time.unscaledDeltaTime / .9f)
            {
                king.Root.localRotation = Quaternion.Euler((king.Piece.Side == Side.White ? 1 : -1) * 14 * Mathf.Sin(t * Mathf.PI), 0, 0);
                yield return null;
            }
            if (king.Root != null) king.Root.localRotation = Quaternion.identity;
        }

        // ---------- Ziehen ----------

        public void BeginDrag(int square) { _dragged = _at[square]; }

        public void DragTo(Vector3 world)
        {
            if (_dragged == null) return;
            var target = new Vector3(world.x, _flat ? .1f : .35f, world.z);
            _dragged.Root.localPosition = Vector3.Lerp(_dragged.Root.localPosition, target, 1 - Mathf.Exp(-30 * Time.unscaledDeltaTime));
        }

        /// <summary>Ende des Ziehens. Bei Misserfolg gleitet die Figur zurueck.</summary>
        public void EndDrag(bool moved)
        {
            if (_dragged != null && !moved) StartCoroutine(Slide(_dragged, ToWorld(_dragged.Square), .16f, 0));
            _dragged = null;
        }

        /// <summary>Hoehe der gezogenen Figur, damit sie unter dem Zeiger bleibt.</summary>
        public float DragPlane { get { return _flat ? .1f : .6f; } }

        // ---------- Trefferpruefung ----------

        public bool TryPickPiece(Ray ray, out int square)
        {
            square = -1;
            float best = float.MaxValue;
            if (!_flat)
                foreach (var p in _all)
                {
                    // Naeherung: Abstand des Strahls zur senkrechten Figurenachse.
                    var foot = p.Root.position;
                    float height = _set.Meshes[(int)p.Piece.Kind - 1].bounds.size.y;
                    for (int i = 0; i <= 4; i++)
                    {
                        var c = foot + Vector3.up * (height * (i + .5f) / 5f);
                        float along = Vector3.Dot(c - ray.origin, ray.direction);
                        float miss = Vector3.Distance(c, ray.origin + ray.direction * along);
                        if (miss < (i == 0 ? .36f : .22f) && along < best) { best = along; square = p.Square; }
                    }
                }
            int plane;
            if (square < 0 && TryPickSquare(ray, 0, out plane) && _at[plane] != null) square = plane;
            return square >= 0;
        }

        public static bool TryPickSquare(Ray ray, float height, out int square)
        {
            Vector3 hit;
            square = -1;
            if (!Hit(ray, height, out hit)) return false;
            int f = Mathf.FloorToInt(hit.x + 4), r = Mathf.FloorToInt(hit.z + 4);
            if (f < 0 || f > 7 || r < 0 || r > 7) return false;
            square = Square.Of(f, r);
            return true;
        }

        public static bool Hit(Ray ray, float height, out Vector3 point)
        {
            float t = (height - ray.origin.y) / ray.direction.y;
            point = ray.origin + ray.direction * t;
            return t > 0 && Mathf.Abs(ray.direction.y) > 1e-4f;
        }

        // ---------- Markierungen ----------

        public void ShowSelection(int square, List<ChessMove> moves, ChessGame game, bool showTargets)
        {
            ClearSelection();
            _selectionMarks.Add(Mark(_assets.FrameMark, square, _theme.Select, .006f));
            if (!showTargets) return;
            var done = new HashSet<int>();
            foreach (var m in moves)
            {
                if (!done.Add(m.To)) continue;
                bool capture = !game[m.To].IsEmpty || (game[m.From].Kind == PieceKind.Pawn && Square.File(m.From) != Square.File(m.To));
                _selectionMarks.Add(Mark(capture ? _assets.Ring : _assets.Dot, m.To, _theme.Select, .010f));
            }
        }

        public void ClearSelection() { Recycle(_selectionMarks); }

        public void ShowHint(string uci)
        {
            foreach (var g in _hintMarks) { Destroy(g.GetComponent<MeshFilter>().sharedMesh); Destroy(g); }
            _hintMarks.Clear();
            ChessMove m;
            if (!ChessMove.TryParseUci(uci, out m)) return;
            Vector3 a = ToWorld(m.From, .03f), b = ToWorld(m.To, .03f);
            var r = Part("Pfeil", BoardMeshes.Arrow(Vector3.Distance(a, b) - .08f));
            r.sharedMaterial = _assets.Arrow;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.transform.localPosition = a;
            r.transform.localRotation = Quaternion.LookRotation(b - a);
            _hintMarks.Add(r.gameObject);
        }

        private GameObject Mark(Material material, int square, Color color, float height, float scale = 1f)
        {
            GameObject go;
            if (_markPool.Count > 0) { go = _markPool.Pop(); go.SetActive(true); }
            else
            {
                go = Part("Markierung", _tile).gameObject;
                go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
            go.transform.localPosition = ToWorld(square, height);
            go.transform.localScale = Vector3.one * scale;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", color);
            renderer.SetPropertyBlock(block);
            return go;
        }

        private void Release(GameObject go) { go.SetActive(false); _markPool.Push(go); }
        private void Recycle(List<GameObject> marks) { foreach (var m in marks) Release(m); marks.Clear(); }
    }
}
