using System;
using System.Collections.Generic;
using ChessMaster.ChessAI;
using ChessMaster.ChessCore;
using ChessMaster.Client.Data;
using UnityEngine;
using UnityEngine.UIElements;

namespace ChessMaster.Client.UI
{
    public sealed partial class UiRoot
    {
        private Action<KeyCode> _reviewKeys;

        /// <summary>Partie nachspielen und mit Stockfish auswerten.</summary>
        public void ShowReview(GameRecord record, Action back, bool analyzeNow = false)
        {
            ChessGame full;
            try { full = ChessGame.FromUciMoves(record.Moves, record.StartFen); }
            catch (FormatException e) { Toast(e.Message, true); return; }
            CloseDialog();
            _screens.Clear();
            _onUpdate = null; _input.Enabled = false;
            _app.Rig.SetOrbit(false);
            var view = record.PlayerColor == ChessMaster.Protocol.Colors.Black ? Side.Black : Side.White;
            _app.Board.SetViewSide(view); _app.Rig.SetSide(view);

            var shown = new ChessGame(record.StartFen);
            GameAnalysis analysis = null;
            bool open = true, running = false;
            var side = Box("side", "review");
            _screens.Add(side);
            var head = Box("row");
            var names = Text(record.White + " – " + record.Black, "strong", "grow");
            names.style.whiteSpace = WhiteSpace.Normal;
            head.Add(names); 
            Action leave = () =>
            {
                open = false;
                if (running) _app.Engine.Cancel();
                _app.LeaveMatch();
                back();
            };
            head.Add(Btn("Zurück", leave, "slim"));
            side.Add(head);
            side.Add(Text(record.Result.Replace("1/2", "½").Replace("-", " : ") + (record.Reason == null ? "" : "  ·  " + Texts.Reason(record.Reason)), "small", "muted"));
            var graph = new EvalGraph();
            graph.AddToClassList("graph"); graph.AddToClassList("hidden");
            var progress = Box("progress", "hidden"); var bar = new VisualElement(); progress.Add(bar);
            var note = Text("", "text", "small"); note.style.minHeight = 40; note.style.marginTop = 8;
            Action<int> go = null;
            var moves = new MoveList(p => go(p));
            moves.Root.AddToClassList("moves");
            Button analyze = null;

            go = ply =>
            {
                ply = Mathf.Clamp(ply, 0, full.Ply);
                MoveRecord r;
                if (ply == shown.Ply + 1 && shown.TryMove(full.History[shown.Ply].Move, out r)) _app.Board.PlayMove(r, shown, false, _app.PlaySound);
                else
                {
                    while (shown.Ply > ply) shown.Undo();
                    while (shown.Ply < ply) shown.TryMove(full.History[shown.Ply].Move, out r);
                    _app.Board.SetPosition(shown);
                }
                moves.Show(full.History, ply, analysis == null ? null : analysis.Moves);
                graph.Current = ply;
                note.text = "";
                if (analysis == null || ply == 0) { if (analysis != null) note.text = "Genauigkeit: Weiß " + analysis.WhiteAccuracy + " %, Schwarz " + analysis.BlackAccuracy + " %"; return; }
                var a = analysis.Moves[ply - 1];
                string eval = a.MateWhite.HasValue ? "Matt in " + Math.Abs(a.MateWhite.Value) : (a.EvalWhite >= 0 ? "+" : "–") + (Math.Abs(a.EvalWhite) >= 9999 ? "Matt" : (Math.Abs(a.EvalWhite) / 100f).ToString("0.0"));
                note.text = "Bewertung " + eval + ".  " + (a.Explanation == null ? (a.Quality == MoveQuality.Best ? "Bester Zug." : "Guter Zug.") : Localized(a));
                if (a.Quality >= MoveQuality.Inaccuracy) ShowBetter(shown, a);
            };
            graph.Clicked += p => go(p);

            Action start = async () =>
            {
                if (running) return;
                running = true;
                analyze.SetEnabled(false); analyze.text = "Analyse läuft …";
                progress.RemoveFromClassList("hidden");
                try
                {
                    var result = await _app.Engine.Analyze(full, new EngineSettings { Depth = Platform.IsWeb ? 12 : 16, MoveTimeMs = Platform.IsWeb ? 500 : 700 },
                        (done, total) => { if (open) bar.style.width = Length.Percent(100f * done / total); });
                    if (!open) return;
                    analysis = result;
                    graph.SetData(result);
                    graph.RemoveFromClassList("hidden");
                    analyze.AddToClassList("hidden");
                    go(shown.Ply);
                    if (shown.Ply == 0) note.text = "Genauigkeit: Weiß " + result.WhiteAccuracy + " %, Schwarz " + result.BlackAccuracy + " %";
                }
                catch (OperationCanceledException) { }
                catch (EngineException e) { if (open) { Toast(e.Message, true); analyze.SetEnabled(true); analyze.text = "Mit Stockfish analysieren"; } }
                finally { running = false; progress.AddToClassList("hidden"); }
            };
            analyze = Btn("Mit Stockfish analysieren", start, "primary");
            analyze.SetEnabled(full.Ply > 0);
            side.Add(graph); side.Add(progress); side.Add(note); side.Add(moves.Root); side.Add(analyze);
            var nav = Box("row");
            nav.Add(Btn("«", () => go(0), "slim", "flex")); nav.Add(Btn("‹", () => go(shown.Ply - 1), "slim", "flex"));
            nav.Add(Btn("›", () => go(shown.Ply + 1), "slim", "flex")); nav.Add(Btn("»", () => go(full.Ply), "slim", "flex"));
            nav.Add(Btn("PGN kopieren", () => { Platform.Copy(record.ToPgn()); Toast("PGN in die Zwischenablage kopiert"); }, "slim", "last"));
            side.Add(nav);

            Action fit = () => { float k = _panel.scale; if (_portrait) _app.Rig.SetInsets(0, 0, 0, side.worldBound.height * k); else _app.Rig.SetInsets(0, side.worldBound.width * k, 0, 0); };
            side.RegisterCallback<GeometryChangedEvent>(_ => fit());
            _onLayout = null; _onBack = leave;
            _reviewKeys = key =>
            {
                if (key == KeyCode.RightArrow) go(shown.Ply + 1); else if (key == KeyCode.LeftArrow) go(shown.Ply - 1);
                else if (key == KeyCode.Home) go(0); else if (key == KeyCode.End) go(full.Ply);
            };
            go(analyzeNow ? 0 : full.Ply);
            if (analyzeNow) start();
        }

        /// <summary>Zeigt den besseren Zug als Pfeil, sobald die Zuganimation beendet ist.</summary>
        private void ShowBetter(ChessGame shown, MoveAnalysis a)
        {
            int ply = shown.Ply;
            _root.schedule.Execute(() => { if (shown.Ply == ply) _app.Board.ShowHint(a.BestUci); }).ExecuteLater(550);
        }

        private static string Localized(MoveAnalysis a)
        {
            // Zugangaben in den Erklaerungen in deutsche Notation uebertragen.
            return System.Text.RegularExpressions.Regex.Replace(a.Explanation, @"\b[NBRQ](?=[a-h1-8]?[a-h1-8]?x?[a-h][1-8])", m => MoveList.Localize(m.Value));
        }
    }

    /// <summary>Bewertungsverlauf: helle Flaeche = Vorteil Weiss.</summary>
    internal sealed class EvalGraph : VisualElement
    {
        private GameAnalysis _data;
        private int _current;
        public event Action<int> Clicked;

        public int Current { set { _current = value; MarkDirtyRepaint(); } }

        public EvalGraph()
        {
            generateVisualContent += Draw;
            RegisterCallback<PointerDownEvent>(e => { if (_data != null && _data.Moves.Count > 0) Clicked?.Invoke(Mathf.RoundToInt(e.localPosition.x / contentRect.width * _data.Moves.Count)); });
        }

        public void SetData(GameAnalysis data) { _data = data; MarkDirtyRepaint(); }

        private void Draw(MeshGenerationContext c)
        {
            if (_data == null || _data.Moves.Count == 0) return;
            float w = contentRect.width, h = contentRect.height;
            int n = _data.Moves.Count;
            Func<int, Vector2> at = i => new Vector2(w * i / n, i == 0 ? h * .5f : h * (1 - (float)GameAnalyzer.WinPercent(_data.Moves[i - 1].EvalWhite) / 100f));
            var p = c.painter2D;
            p.fillColor = new Color32(0xD9, 0xD3, 0xC1, 255);
            p.BeginPath();
            p.MoveTo(new Vector2(0, h));
            for (int i = 0; i <= n; i++) p.LineTo(at(i));
            p.LineTo(new Vector2(w, h)); p.ClosePath(); p.Fill();
            p.strokeColor = new Color(.5f, .6f, .55f, .6f); p.lineWidth = 1;
            p.BeginPath(); p.MoveTo(new Vector2(0, h * .5f)); p.LineTo(new Vector2(w, h * .5f)); p.Stroke();
            for (int i = 1; i <= n; i++)
            {
                if (_data.Moves[i - 1].Quality < MoveQuality.Mistake) continue;
                p.fillColor = _data.Moves[i - 1].Quality == MoveQuality.Blunder ? new Color32(0xD0, 0x4E, 0x2E, 255) : new Color32(0xD9, 0x8A, 0x3D, 255);
                p.BeginPath(); p.Arc(at(i), 3.5f, 0, 360); p.Fill();
            }
            p.strokeColor = new Color32(0xD9, 0xA4, 0x41, 255); p.lineWidth = 2;
            float x = w * _current / n;
            p.BeginPath(); p.MoveTo(new Vector2(x, 0)); p.LineTo(new Vector2(x, h)); p.Stroke();
        }
    }
}
