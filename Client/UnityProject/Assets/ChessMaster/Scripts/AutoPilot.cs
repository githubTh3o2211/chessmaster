using System;
using System.Collections;
using System.Collections.Generic;
using ChessMaster.ChessCore;
using ChessMaster.Client.Data;
using ChessMaster.Protocol;
using UnityEngine;

namespace ChessMaster.Client
{
    /// <summary>
    /// Steuert echte Builds fuer automatische Plattformtests, siehe Documentation/TESTING.md.
    /// Desktop: --autopilot=SZENARIO, Browser: ?autopilot=SZENARIO. Ergebnisse stehen als "AUTOPILOT ..." im Log.
    /// </summary>
    public sealed class AutoPilot : MonoBehaviour
    {
        private App _app;
        private string _shots;
        private int _seed;

        public static void TryStart(App app)
        {
            string scenario = Argument("autopilot");
            if (string.IsNullOrEmpty(scenario)) return;
            var pilot = app.gameObject.AddComponent<AutoPilot>();
            pilot._app = app;
            pilot._shots = Argument("shots");
            pilot._seed = Environment.TickCount;
            string server = Argument("server");
            if (!string.IsNullOrEmpty(server)) app.Settings.ServerUrl = server;
            int quality;
            if (int.TryParse(Argument("quality"), out quality)) { app.Settings.Quality = quality; app.ApplySettings(); }
            pilot.StartCoroutine(pilot.Run(scenario));
        }

        private static string Argument(string name)
        {
            if (Platform.IsWeb)
            {
                int q = Application.absoluteURL.IndexOf('?');
                if (q >= 0) foreach (string p in Application.absoluteURL.Substring(q + 1).Split('&')) if (p.StartsWith(name + "=")) return Uri.UnescapeDataString(p.Substring(name.Length + 1));
                return null;
            }
            foreach (string a in Environment.GetCommandLineArgs()) if (a.StartsWith("--" + name + "=")) return a.Substring(name.Length + 3);
            return null;
        }

        private static void Log(string text) { Debug.Log("AUTOPILOT " + text); }

        private IEnumerator Run(string scenario)
        {
            yield return null;
            var parts = scenario.Split(new[] { ':' }, 2);
            Log("start " + scenario + " auf " + Application.platform);
            switch (parts[0])
            {
                case "ai": yield return PlayAi(parts.Length > 1 ? parts[1] : "beginner"); break;
                case "engine": yield return EngineCheck(); break;
                case "queue": yield return Queue(parts[1]); break;
                case "lanhost": yield return LanHost(); break;
                case "lanjoin": yield return LanJoin(parts.Length > 1 ? parts[1] : null); break;
                case "tour": yield return Tour(); break;
                case "input": yield return Input(); break;
            }
            Log("fertig");
            if (!Platform.IsWeb) { yield return new WaitForSecondsRealtime(.5f); App.Quit(); }
        }

        /// <summary>Spielt fuer die eigene Seite zufaellige legale Zuege ueber denselben Weg wie die Oberflaeche.</summary>
        private IEnumerator Play(int maxPly, float pause)
        {
            var rng = new System.Random(_seed);
            float limit = Time.realtimeSinceStartup + 240;
            var match = _app.Match;
            while (!match.IsOver && Time.realtimeSinceStartup < limit)
            {
                if (match.HumanCanMove)
                {
                    if (match.Game.Ply >= maxPly) { match.Resign(); yield return new WaitForSecondsRealtime(1); continue; }
                    var moves = match.Game.LegalMoves;
                    if (!match.TryHumanMove(moves[rng.Next(moves.Count)])) Log("FEHLER Zug abgelehnt");
                }
                yield return new WaitForSecondsRealtime(pause);
            }
            Log("ende " + match.Result + " " + match.Reason + " zuege=" + match.Game.Ply + " fen=" + match.Game.Fen);
        }

        private IEnumerator PlayAi(string level)
        {
            var r = _app.NewRecord("ai", Colors.White, new TimeControl(0, 0));
            r.Difficulty = level;
            _app.StartLocal(r);
            yield return Play(24, .05f);
        }

        /// <summary>Misst jede Schwierigkeitsstufe in der echten Laufzeitumgebung.</summary>
        private IEnumerator EngineCheck()
        {
            foreach (var d in ChessAI.Difficulty.All)
            {
                float t = Time.realtimeSinceStartup;
                int frames = Time.frameCount;
                var task = _app.Engine.Search(null, new List<string> { "e2e4", "e7e5", "g1f3" }, d.Settings);
                while (!task.IsCompleted && Time.realtimeSinceStartup - t < 60) yield return null;
                if (task.Status != System.Threading.Tasks.TaskStatus.RanToCompletion) { Log("FEHLER " + d.Id + " " + (task.Exception == null ? "Zeitlimit" : task.Exception.GetBaseException().Message)); continue; }
                float s = Time.realtimeSinceStartup - t;
                string move = ChessAI.MoveSelector.Choose(task.Result, d.Settings, new System.Random(1));
                bool legal = Legal(move);
                Log("engine " + d.Id + " " + move + (legal ? " legal " : " ILLEGAL ") + (s * 1000).ToString("0") + "ms tiefe=" + (task.Result.Best == null ? 0 : task.Result.Best.Depth) + " fps=" + ((Time.frameCount - frames) / Mathf.Max(.001f, s)).ToString("0"));
            }
            Log("engine " + _app.Engine.Name);
        }

        private static bool Legal(string uci) { MoveRecord m; return ChessGame.FromUciMoves(new[] { "e2e4", "e7e5", "g1f3" }).TryMove(uci, out m); }

        /// <summary>Gastanmeldung und Partie ueber das oeffentliche Matchmaking; Argument ist die Bedenkzeit, etwa 180+2.</summary>
        private IEnumerator Queue(string tc)
        {
            string error = null;
            bool done = false;
            _app.Settings.Token = null;
            _app.Api.Guest(Application.platform.ToString().Replace("Player", ""), () => done = true, e => { error = e; done = true; });
            while (!done) yield return null;
            if (error != null) { Log("FEHLER " + error); yield break; }
            var c = _app.ConnectOnline().Connection;
            yield return Wait(() => c.State == GameClient.ConnectionState.Online, 15, "Verbindung");
            var p = tc.Split('+');
            c.Send(new QueueJoin { TimeControl = new TimeControl(int.Parse(p[0]), int.Parse(p[1])) });
            yield return Wait(() => _app.Match is NetworkMatch, 120, "Gegner");
            if (_app.Match != null) { Log("partie " + _app.Match.Record.White + " - " + _app.Match.Record.Black); yield return Play(30, .15f); }
        }

        private IEnumerator LanHost()
        {
            _app.Settings.PlayerName = Application.platform.ToString().Replace("Player", "");
            _app.HostLan();
            yield return Wait(() => _app.Lan.Connection.State == GameClient.ConnectionState.Online, 10, "Host");
            _app.Lan.Connection.Send(new RoomCreate { TimeControl = new TimeControl(300, 2), Private = false });
            Log("lanhost " + string.Join(",", _app.LanHost.Addresses.ToArray()));
            yield return Wait(() => _app.Match is NetworkMatch, 120, "Mitspieler");
            if (_app.Match != null) { Log("partie " + _app.Match.Record.White + " - " + _app.Match.Record.Black); yield return Play(30, .15f); }
            yield return new WaitForSecondsRealtime(2);
        }

        private IEnumerator LanJoin(string address)
        {
            _app.Settings.PlayerName = Application.platform.ToString().Replace("Player", "");
            string url = address == null ? null : UI.UiRoot.LanUrl(address);
            if (url == null)
            {
                using (var browser = new Lan.LanBrowser())
                {
                    yield return Wait(() => browser.Services.Count > 0, 30, "mDNS");
                    if (browser.Services.Count == 0) yield break;
                    url = browser.Services[0].Url;
                }
                Log("gefunden " + url);
            }
            _app.Ui.JoinLan(url, "");
            yield return Wait(() => _app.Match is NetworkMatch, 30, "Partie");
            if (_app.Match != null) yield return Play(30, .15f);
        }

        /// <summary>Meldet die Bildschirmlage der Felder und jeden Zug, damit ein aeusserer Test echte Maus- und Touch-Eingaben senden kann.</summary>
        private IEnumerator Input()
        {
            var r = _app.NewRecord("local", Colors.White, new TimeControl(0, 0));
            _app.StartLocal(r);
            _app.Match.MovePlayed += m => Log("zug " + m.Uci);
            string last = null;
            while (_app.Match != null && !_app.Match.IsOver)
            {
                var text = new System.Text.StringBuilder("felder");
                for (int sq = 0; sq < 64; sq++)
                {
                    var p = _app.Rig.Camera.WorldToScreenPoint(BoardView.ToWorld(sq));
                    text.Append(' ').Append(Square.Name(sq)).Append(':').Append(Mathf.RoundToInt(p.x * 1000 / Screen.width)).Append(',').Append(Mathf.RoundToInt((Screen.height - p.y) * 1000 / Screen.height));
                }
                if (text.ToString() != last && !_app.Board.Animating) Log(last = text.ToString());
                yield return new WaitForSecondsRealtime(.25f);
            }
            Log("ende " + (_app.Match == null ? "-" : _app.Match.Result));
        }

        private static IEnumerator Wait(Func<bool> condition, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < end) yield return null;
            if (!condition()) Log("FEHLER Zeitlimit " + what);
        }

        /// <summary>Oeffnet die wichtigsten Ansichten und legt Bildschirmfotos ab.</summary>
        private IEnumerator Tour()
        {
            var u = _app.Ui;
            yield return Shot("01-menue", 1.5f);
            foreach (string s in new[] { "ShowSinglePlayer", "ShowLan", "ShowSettings", "ShowHistory", "ShowStats" }) { Call(u, s); yield return Shot("02-" + s, .8f); }
            var moves = "e2e4 e7e5 g1f3 b8c6 f1c4 g8f6 f3g5 d7d5 e4d5 f6d5 g5f7 e8f7 d1f3".Split(' ');
            foreach (string theme in new[] { "classic", "modern", "minimal" })
            {
                _app.Settings.Theme = theme; _app.ApplySettings();
                var r = _app.NewRecord("local", Colors.White, new TimeControl(300, 2));
                _app.StartLocal(r);
                yield return new WaitForSecondsRealtime(.6f);
                foreach (string m in moves) { ChessMove c; ChessMove.TryParseUci(m, out c); _app.Match.TryHumanMove(c); while (_app.Board.Animating) yield return null; }
                yield return Shot("03-" + theme, .8f);
                Storage.DeleteGame(r);
            }
            _app.Settings.View2D = true; _app.Settings.Theme = "classic"; _app.ApplySettings();
            yield return Shot("04-2d", 1.5f);
            _app.Settings.View2D = false; _app.ApplySettings();
            _app.LeaveMatch();
            var mate = _app.NewRecord("local", Colors.White, new TimeControl(0, 0));
            _app.StartLocal(mate);
            foreach (string m in new[] { "e2e4", "e7e5", "d1h5", "b8c6", "f1c4", "g8f6", "h5f7" }) { ChessMove c; ChessMove.TryParseUci(m, out c); _app.Match.TryHumanMove(c); while (_app.Board.Animating) yield return null; }
            yield return Shot("05-matt", 2.8f);
            _app.LeaveMatch();
            u.ShowReview(mate, u.ShowMenu, true);
            yield return Shot("06-analyse", 7f);
        }

        private static void Call(object target, string method) { target.GetType().GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public).Invoke(target, null); }

        private IEnumerator Shot(string name, float delay)
        {
            yield return new WaitForSecondsRealtime(delay);
            if (string.IsNullOrEmpty(_shots)) yield break;
            System.IO.Directory.CreateDirectory(_shots);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(_shots, name + ".png"));
            yield return null; yield return null;
        }
    }
}
