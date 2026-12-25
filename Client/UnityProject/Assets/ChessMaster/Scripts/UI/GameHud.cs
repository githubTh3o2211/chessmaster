using System;
using System.Collections.Generic;
using ChessMaster.ChessAI;
using ChessMaster.ChessCore;
using ChessMaster.Client.Data;
using ChessMaster.Protocol;
using UnityEngine;
using UnityEngine.UIElements;

namespace ChessMaster.Client.UI
{
    public sealed partial class UiRoot
    {
        private sealed class PlayerCard { public VisualElement Root, Captured; public Label Name, Clock; public Side Side; public int LastSecond = -1; }

        private bool _drawPromptOpen;
        private int _ownOfferPly = -1;

        /// <summary>Partieansicht: Querformat mit Seitenleiste, Hochformat mit Kopf- und Fussleiste.</summary>
        public void ShowGame(Match match)
        {
            _screens.Clear(); CloseDialog();
            _reviewKeys = null; _drawPromptOpen = false; _ownOfferPly = -1;
            _input.Enabled = true; _input.ClearSelection();
            _onBack = () => ShowPause(match);

            var top = Box("topbar"); var side = Box("side");
            _screens.Add(top); _screens.Add(side);
            var opponent = Card(match, match.ViewSide.Opponent()); var me = Card(match, match.ViewSide);
            var status = Text("", "status");
            var moves = new MoveList(null);
            moves.Root.AddToClassList("moves");
            var actions = Box("row");
            var undo = Btn("Zurück", match.Undo, "slim", "flex");
            undo.tooltip = "Letzten Zug zurücknehmen";
            var hint = Btn("Tipp", () => Hint(match), "slim", "flex");
            var draw = Btn("Remis", () => Confirm("Remis anbieten?", "Dein Gegner kann annehmen oder ablehnen.", "Remis anbieten", () => ((NetworkMatch)match).Remote.Draw(DrawAction.Offer)), "slim", "flex");
            var resign = Btn("Aufgeben", () => Confirm("Partie aufgeben?", "Die Partie zählt dann als verloren.", "Aufgeben", match.Resign), "slim", "flex", "danger");
            var menu = Btn("Menü", () => ShowPause(match), "slim", "flex", "last");
            bool local = match is LocalMatch;
            if (local) { actions.Add(undo); actions.Add(hint); } else actions.Add(draw);
            actions.Add(resign); actions.Add(menu);

            Action arrange = () =>
            {
                top.Clear(); side.Clear();
                top.EnableInClassList("hidden", !_portrait);
                moves.SetStrip(_portrait);
                if (_portrait) { top.Add(opponent.Root); side.Add(me.Root); side.Add(status); side.Add(moves.Root); side.Add(actions); }
                else { side.Add(opponent.Root); side.Add(Text(match.Subtitle, "small", "muted")); side.Add(status); side.Add(moves.Root); side.Add(me.Root); side.Add(actions); }
            };
            Action fit = () =>
            {
                float k = _panel.scale;
                if (_portrait) _app.Rig.SetInsets(0, 0, top.worldBound.height * k, side.worldBound.height * k);
                else _app.Rig.SetInsets(0, side.worldBound.width * k, 0, 0);
            };
            _onLayout = arrange;
            side.RegisterCallback<GeometryChangedEvent>(_ => fit());
            top.RegisterCallback<GeometryChangedEvent>(_ => fit());
            arrange();

            Action refresh = () =>
            {
                if (_app.Match != match) return;
                moves.Show(match.Game.History, match.Game.Ply);
                FillCard(match, opponent); FillCard(match, me);
                undo.SetEnabled(match.CanUndo); hint.SetEnabled(match.CanHint); draw.SetEnabled(match.CanOfferDraw); resign.SetEnabled(!match.IsOver);
                if (!match.HumanCanMove) _input.ClearSelection();
                AskDraw(match as NetworkMatch);
            };
            match.Changed += refresh;
            refresh();
            _onUpdate = () =>
            {
                string s = match.IsOver ? Texts.Outcome(match) + ": " + Texts.Reason(match.Reason)
                    : match.Status ?? (match.Game.InCheck ? "Schach! " : "") + (match.HumanCanMove ? (match.Record.PlayerColor == null ? match.Name(match.Game.SideToMove) + " ist am Zug" : "Du bist am Zug") : "Gegner ist am Zug");
                if (status.text != s) status.text = s;
                Tick(match, opponent); Tick(match, me);
            };
        }

        private PlayerCard Card(Match match, Side side)
        {
            var c = new PlayerCard { Side = side, Root = Box("player"), Name = Text(match.Name(side), "name"), Captured = Box("captured"), Clock = Text("", "clock") };
            var icon = Box("avatar");
            icon.style.backgroundImage = _app.Assets.IconOf(new Piece(side, PieceKind.King));
            var middle = Box("grow");
            middle.Add(c.Name); middle.Add(c.Captured);
            c.Root.Add(icon); c.Root.Add(middle); c.Root.Add(c.Clock);
            c.Clock.EnableInClassList("hidden", match.ClockMs(side) < 0);
            return c;
        }

        private static readonly int[] PieceValues = { 0, 1, 3, 3, 5, 9, 0 };

        /// <summary>Zeigt die von dieser Seite geschlagenen Figuren und den Materialvorsprung.</summary>
        private void FillCard(Match match, PlayerCard c)
        {
            c.Name.text = match.Name(c.Side);
            c.Captured.Clear();
            var taken = new List<Piece>();
            foreach (var m in match.Game.History) if (!m.Captured.IsEmpty && m.Piece.Side == c.Side) taken.Add(m.Captured);
            taken.Sort((a, b) => a.Kind.CompareTo(b.Kind));
            foreach (var p in taken) { var e = Box("piece"); e.EnableInClassList("dark", p.Side == Side.Black); e.style.backgroundImage = _app.Assets.IconOf(p); c.Captured.Add(e); }
            int balance = 0;
            for (int sq = 0; sq < 64; sq++) { var p = match.Game[sq]; if (!p.IsEmpty) balance += p.Side == c.Side ? PieceValues[(int)p.Kind] : -PieceValues[(int)p.Kind]; }
            if (balance > 0) c.Captured.Add(Text("+" + balance));
        }

        private void Tick(Match match, PlayerCard c)
        {
            long ms = match.ClockMs(c.Side);
            if (ms < 0) return;
            string s = Texts.Clock(ms);
            if (c.Clock.text != s) c.Clock.text = s;
            bool turn = !match.IsOver && match.Game.SideToMove == c.Side && !match.Paused;
            bool low = ms < Math.Min(20000, match.Record.BaseSeconds * 100L + 5000) && !match.IsOver;
            c.Clock.EnableInClassList("run", turn && !low);
            c.Clock.EnableInClassList("low", turn && low);
            int second = (int)(ms / 1000);
            if (turn && c.Side == match.ViewSide && second < 10 && second != c.LastSecond && c.LastSecond >= 0) _app.PlaySound("tick");
            c.LastSecond = second;
        }

        private async void Hint(Match match)
        {
            int ply = match.Game.Ply;
            try
            {
                var r = await _app.Engine.Search(match.Game.StartFen, match.Game.UciMoves(), new EngineSettings { MoveTimeMs = 700 });
                if (_app.Match == match && match.Game.Ply == ply && match.HumanCanMove) _app.Board.ShowHint(r.BestMove);
            }
            catch (OperationCanceledException) { }
            catch (EngineException e) { Toast(e.Message, true); }
        }

        private void AskDraw(NetworkMatch match)
        {
            if (match == null) return;
            if (match.Remote.DrawOfferBy == match.ViewSide) { if (_ownOfferPly < 0) _ownOfferPly = match.Game.Ply; }
            else if (_ownOfferPly >= 0)
            {
                // Verfallen durch den eigenen Zug ist keine Ablehnung.
                if (!match.IsOver && (match.Game.Ply == _ownOfferPly || match.Game.SideToMove == match.ViewSide)) Toast("Dein Remisangebot wurde abgelehnt");
                _ownOfferPly = -1;
            }
            bool offered = !match.IsOver && match.Remote.DrawOfferBy == match.ViewSide.Opponent();
            if (!offered) { if (_drawPromptOpen) { _drawPromptOpen = false; CloseDialog(); } return; }
            if (_drawPromptOpen) return;
            _drawPromptOpen = true;
            var d = Dialog("Remisangebot", false);
            d.Add(Text("Dein Gegner möchte die Partie unentschieden beenden.", "text", "muted"));
            var row = Box("row");
            row.Add(Btn("Ablehnen", () => { _drawPromptOpen = false; CloseDialog(); match.Remote.Draw(DrawAction.Decline); }, "flex"));
            row.Add(Btn("Annehmen", () => { _drawPromptOpen = false; CloseDialog(); match.Remote.Draw(DrawAction.Accept); }, "flex", "primary", "last"));
            d.Add(row);
        }

        private void ShowPause(Match match)
        {
            var local = match as LocalMatch;
            if (local != null) match.Paused = true;
            var d = Dialog(local != null && !match.IsOver ? "Pause" : "Partie");
            _dialogClosed = () => { if (local != null && _app.Match == match) match.Paused = false; };
            d.Add(Btn(match.IsOver ? "Schließen" : "Weiterspielen", CloseDialog, "primary"));
            d.Add(Btn(_app.Settings.View2D ? "3D-Ansicht" : "2D-Ansicht", () => { _app.Settings.View2D = !_app.Settings.View2D; _app.SaveSettings(); _app.ApplySettings(); CloseDialog(); }));
            d.Add(Btn("Kamera zurücksetzen", () => { _app.Rig.ResetView(); CloseDialog(); }));
            d.Add(Btn("Einstellungen", () => { var closed = _dialogClosed; _dialogClosed = null; CloseDialog(); ShowSettingsDialog(closed); }));
            bool network = local == null && !match.IsOver;
            d.Add(Btn(network ? "Aufgeben und verlassen" : local != null && !match.IsOver ? "Speichern und verlassen" : "Zum Hauptmenü", () =>
            {
                _dialogClosed = null; CloseDialog();
                _app.LeaveMatch();
                if (match is NetworkMatch && match.Record.Mode == "lan") _app.CloseLan();
                ShowMenu();
            }, network ? "danger" : "btn"));
        }

        public void ShowGameOver(Match match)
        {
            if (_app.Match != match) return;
            var d = Dialog(Texts.Outcome(match));
            d.Add(Text(Texts.Reason(match.Reason) + (match.Result == "*" ? "" : "  ·  " + match.Result.Replace("1/2", "½").Replace("-", " : ")), "text", "muted"));
            var rating = Text("", "text", "strong");
            d.Add(rating);
            var network = match as NetworkMatch;
            if (network != null)
            {
                Button rematch = null;
                rematch = Btn("Revanche", () => { network.Remote.RequestRematch(); rematch.SetEnabled(false); }, "primary");
                d.Add(rematch);
                Action update = () =>
                {
                    if (network.RatingDelta.HasValue) rating.text = "Wertung: " + (network.RatingDelta.Value < 0 ? "−" : "+") + Math.Abs(network.RatingDelta.Value);
                    string mine = match.ViewSide == Side.White ? Colors.White : Colors.Black;
                    if (network.RematchBy != null) rematch.text = network.RematchBy == mine ? "Warte auf Antwort …" : "Revanche annehmen";
                };
                match.Changed += update;
                update();
            }
            else d.Add(Btn("Neue Partie", () =>
            {
                var r = match.Record;
                var tc = new TimeControl(r.BaseSeconds, r.IncrementSeconds);
                // Farben wechseln wie bei einer Revanche.
                var next = _app.NewRecord(r.Mode, r.PlayerColor == Colors.White ? Colors.Black : Colors.White, tc);
                next.Difficulty = r.Difficulty; next.SkillLevel = r.SkillLevel; next.SearchDepth = r.SearchDepth; next.ThinkMs = r.ThinkMs;
                _app.StartLocal(next);
            }, "primary"));
            if (match.Game.Ply > 1) d.Add(Btn("Partie analysieren", () => { CloseDialog(); var g = match.Record; _app.LeaveMatch(); ShowReview(g, ShowMenu, true); }));
            d.Add(Btn("Brett ansehen", CloseDialog));
            d.Add(Btn("Zum Hauptmenü", () => { CloseDialog(); _app.LeaveMatch(); if (match.Record.Mode == "lan") _app.CloseLan(); ShowMenu(); }));
        }
    }

    /// <summary>Zugliste als Tabelle (Seitenleiste) oder einzeiliger Streifen (Hochformat).</summary>
    internal sealed class MoveList
    {
        public readonly ScrollView Root = new ScrollView(ScrollViewMode.Vertical);
        private readonly Action<int> _select;
        private readonly List<Button> _buttons = new List<Button>();
        private string _key;

        public MoveList(Action<int> select) { _select = select; Root.horizontalScrollerVisibility = ScrollerVisibility.Hidden; }

        public void SetStrip(bool strip)
        {
            Root.mode = strip ? ScrollViewMode.Horizontal : ScrollViewMode.Vertical;
            Root.verticalScrollerVisibility = strip ? ScrollerVisibility.Hidden : ScrollerVisibility.Auto;
            Root.contentContainer.EnableInClassList("strip", strip);
        }

        /// <param name="current">Halbzug, der hervorgehoben wird (0 = Ausgangsstellung)</param>
        public void Show(IReadOnlyList<MoveRecord> moves, int current, IReadOnlyList<MoveAnalysis> analysis = null)
        {
            string key = moves.Count + "|" + (moves.Count > 0 ? moves[moves.Count - 1].FenAfter : "") + "|" + (analysis == null ? 0 : analysis.Count);
            if (key != _key)
            {
                _key = key;
                Root.Clear(); _buttons.Clear();
                VisualElement row = null;
                for (int i = 0; i < moves.Count; i++)
                {
                    var fen = moves[i].FenBefore.Split(' ');
                    if (row == null || fen[1] == "w")
                    {
                        row = new VisualElement();
                        row.AddToClassList("moverow");
                        var no = new Label(fen[5] + ".");
                        no.AddToClassList("no");
                        row.Add(no);
                        Root.Add(row);
                        if (fen[1] == "b") { var gap = new Label("…"); gap.AddToClassList("move"); row.Add(gap); }
                    }
                    int ply = i + 1;
                    string mark = "";
                    if (analysis != null && i < analysis.Count) mark = analysis[i].Quality == MoveQuality.Blunder ? "??" : analysis[i].Quality == MoveQuality.Mistake ? "?" : analysis[i].Quality == MoveQuality.Inaccuracy ? "?!" : "";
                    var b = new Button(() => { if (_select != null) _select(ply); }) { text = Localize(moves[i].San) + mark };
                    b.ClearClassList();
                    b.AddToClassList("move");
                    b.focusable = false;
                    if (_select == null) b.pickingMode = PickingMode.Ignore;
                    if (mark != "") b.AddToClassList("q" + (int)analysis[i].Quality);
                    _buttons.Add(b);
                    row.Add(b);
                }
            }
            for (int i = 0; i < _buttons.Count; i++) _buttons[i].EnableInClassList("on", i == current - 1);
            if (current > 0 && current <= _buttons.Count)
            {
                var target = _buttons[current - 1];
                Root.schedule.Execute(() => { if (target.panel != null && Root.contentContainer.Contains(target)) Root.ScrollTo(target); }).ExecuteLater(30);
            }
        }

        /// <summary>Deutsche Figurenbuchstaben nur fuer die Anzeige; PGN bleibt international.</summary>
        internal static string Localize(string san)
        {
            var c = san.ToCharArray();
            for (int i = 0; i < c.Length; i++)
                switch (c[i]) { case 'N': c[i] = 'S'; break; case 'B': c[i] = 'L'; break; case 'R': c[i] = 'T'; break; case 'Q': c[i] = 'D'; break; }
            return new string(c);
        }
    }
}
