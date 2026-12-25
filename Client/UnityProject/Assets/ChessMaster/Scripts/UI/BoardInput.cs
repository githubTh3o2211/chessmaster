using System.Collections.Generic;
using ChessMaster.ChessCore;
using UnityEngine;
using UnityEngine.UIElements;

namespace ChessMaster.Client.UI
{
    /// <summary>
    /// Maus und Touch auf dem Brett: Antippen, Ziehen, Kameradrehung (freie Flaeche oder rechte Taste), Zoom (Rad, zwei Finger).
    /// </summary>
    public sealed class BoardInput
    {
        private readonly App _app;
        private readonly UiRoot _ui;
        private readonly VisualElement _surface;
        private readonly Dictionary<int, Vector2> _pointers = new Dictionary<int, Vector2>();
        private int _selected = -1, _pressed = -1, _dragPointer = -1;
        private bool _dragging, _wasSelected, _rotating;
        private Vector2 _pressedAt;

        public bool Enabled { get; set; }
        public bool LastMoveWasDragged { get; private set; }

        public BoardInput(App app, UiRoot ui, VisualElement surface)
        {
            _app = app; _ui = ui; _surface = surface;
            surface.RegisterCallback<PointerDownEvent>(OnDown);
            surface.RegisterCallback<PointerMoveEvent>(OnMove);
            surface.RegisterCallback<PointerUpEvent>(e => OnUp(e.pointerId, e.position));
            surface.RegisterCallback<PointerCancelEvent>(e => Abort(e.pointerId));
            surface.RegisterCallback<PointerCaptureOutEvent>(e => Abort(e.pointerId));
            surface.RegisterCallback<WheelEvent>(e => _app.Rig.Zoom(e.delta.y > 0 ? 1.08f : 1 / 1.08f));
        }

        private Ray RayAt(Vector2 panel)
        {
            return _app.Rig.Camera.ScreenPointToRay(new Vector3(panel.x * _ui.Scale, Screen.height - panel.y * _ui.Scale));
        }

        private void OnDown(PointerDownEvent e)
        {
            _pointers[e.pointerId] = e.position;
            _surface.CapturePointer(e.pointerId);
            if (_pointers.Count == 2) { CancelDrag(); _rotating = false; return; }
            var match = _app.Match;
            _pressedAt = e.position;
            _dragging = false; _pressed = -1; _rotating = true;
            if (!Enabled || match == null || e.button == 1 || e.button == 2) return;

            var ray = RayAt(e.position);
            int square, piece;
            // Bei gewaehlter Figur hat das Zielfeld unter dem Zeiger Vorrang vor hohen Figuren davor.
            if (_selected >= 0 && BoardView.TryPickSquare(ray, 0, out square) && IsTarget(match, square)) { _rotating = false; _pressed = -2; return; }
            bool hit = _app.Board.TryPickPiece(ray, out piece);
            if (hit && _selected >= 0 && IsTarget(match, piece)) { _rotating = false; _pressed = -2; return; }
            // Verdeckt eine unbewegliche oder fremde Figur das angeklickte Feld, ist die ziehbare Figur dort gemeint (Koenig e1 vor Bauer e2).
            if (hit && !CanStart(match, piece) && BoardView.TryPickSquare(ray, 0, out square) && CanStart(match, square)) piece = square;
            if (hit && match.HumanCanMove && match.Game[piece].Side == match.Game.SideToMove)
            {
                _rotating = false;
                _wasSelected = _selected == piece;
                _pressed = piece; _dragPointer = e.pointerId;
                Select(match, piece);
            }
        }

        private static bool CanStart(Match m, int square) { return m.Game[square].Side == m.Game.SideToMove && m.Game.LegalMovesFrom(square).Count > 0; }
        private static bool InSelection(Match m, int from, int to) { return m.Game.LegalMovesFrom(from).Exists(x => x.To == to); }
        private bool IsTarget(Match m, int square) { return m.HumanCanMove && InSelection(m, _selected, square); }

        private void Select(Match match, int square)
        {
            _selected = square;
            _app.Board.ShowSelection(square, match.Game.LegalMovesFrom(square), match.Game, _app.Settings.ShowLegalMoves);
        }

        public void ClearSelection() { _selected = -1; _pressed = -1; CancelDrag(); _app.Board.ClearSelection(); }

        private void OnMove(PointerMoveEvent e)
        {
            Vector2 last, position = e.position;
            if (!_pointers.TryGetValue(e.pointerId, out last)) return;
            if (_pointers.Count == 2)
            {
                Vector2 other = Vector2.zero;
                foreach (var p in _pointers) if (p.Key != e.pointerId) other = p.Value;
                float before = Vector2.Distance(last, other), after = Vector2.Distance(position, other);
                if (before > 10 && after > 10) _app.Rig.Zoom(before / after);
                _app.Rig.Rotate((position - last) * .5f);
            }
            else if (_rotating) _app.Rig.Rotate(position - last);
            else if (_pressed >= 0 && e.pointerId == _dragPointer)
            {
                if (!_dragging && Vector2.Distance(position, _pressedAt) > 7) { _dragging = true; _app.Board.BeginDrag(_pressed); }
                Vector3 world;
                if (_dragging && BoardView.Hit(RayAt(position), _app.Board.DragPlane, out world)) _app.Board.DragTo(world);
            }
            _pointers[e.pointerId] = position;
        }

        private void OnUp(int pointer, Vector2 position)
        {
            if (!_pointers.Remove(pointer)) return;
            if (_surface.HasPointerCapture(pointer)) _surface.ReleasePointer(pointer);
            var match = _app.Match;
            bool click = Vector2.Distance(position, _pressedAt) <= 7;
            if (match == null || !Enabled) { _pressed = -1; return; }
            int square;
            if (_dragging)
            {
                _dragging = false;
                int from = _pressed;
                _pressed = -1;
                bool ok = BoardView.TryPickSquare(RayAt(position), _app.Board.DragPlane, out square) && square != from && match.HumanCanMove && InSelection(match, from, square);
                if (!ok) { _app.Board.EndDrag(false); if (BoardView.TryPickSquare(RayAt(position), _app.Board.DragPlane, out square) && square != from) _app.PlaySound("illegal"); return; }
                Play(match, from, square, true);
                return;
            }
            if (_pressed == -2)
            {
                _pressed = -1;
                var ray = RayAt(position);
                if (!(BoardView.TryPickSquare(ray, 0, out square) && IsTarget(match, square)) && !(_app.Board.TryPickPiece(ray, out square) && IsTarget(match, square))) return;
                Play(match, _selected, square, false);
                return;
            }
            if (_pressed >= 0) { _pressed = -1; if (_wasSelected) ClearSelection(); return; }
            if (click && _rotating) ClearSelection();
            _rotating = false;
        }

        private void Play(Match match, int from, int to, bool dragged)
        {
            if (match.Game.NeedsPromotion(from, to) && !_app.Settings.AutoQueen)
            {
                _ui.AskPromotion(match.Game.SideToMove, kind =>
                {
                    if (kind == PieceKind.None || !match.HumanCanMove) { _app.Board.EndDrag(false); ClearSelection(); return; }
                    Commit(match, new ChessMove(from, to, kind), dragged);
                });
                return;
            }
            Commit(match, new ChessMove(from, to, match.Game.NeedsPromotion(from, to) ? PieceKind.Queen : PieceKind.None), dragged);
        }

        private void Commit(Match match, ChessMove move, bool dragged)
        {
            LastMoveWasDragged = dragged;
            _selected = -1;
            bool ok = match.TryHumanMove(move);
            _app.Board.EndDrag(ok);
            LastMoveWasDragged = false;
            if (!ok) { ClearSelection(); _app.PlaySound("illegal"); }
        }

        private void CancelDrag() { if (_dragging) { _dragging = false; _app.Board.EndDrag(false); } _pressed = -1; }
        private void Abort(int pointer) { if (_pointers.Remove(pointer)) { CancelDrag(); _rotating = false; } }
    }
}
