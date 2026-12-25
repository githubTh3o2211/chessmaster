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
        // ---------- Hauptmenue ----------

        public void ShowMenu()
        {
            var s = Open("menu", null);
            _app.Rig.SetOrbit(true);
            s.Add(Text("ChessMaster", "title"));
            var list = With(new ScrollView { horizontalScrollerVisibility = ScrollerVisibility.Hidden }, "list");
            list.style.marginTop = 18;
            var open = Storage.Games.Find(g => g.CanResume);
            if (open != null) list.Add(Btn("Weiterspielen: " + (open.Mode == "ai" ? DifficultyName(open) : "Zwei Spieler") + ", Zug " + (open.Moves.Count / 2 + 1), () => _app.StartLocal(open), "nav", "resume"));
            list.Add(Btn("Einzelspieler", ShowSinglePlayer, "nav"));
            list.Add(Btn("Online spielen", ShowOnline, "nav"));
            list.Add(Btn("LAN spielen", ShowLan, "nav"));
            list.Add(Btn("Mit Freunden spielen", ShowFriends, "nav"));
            list.Add(Btn("Spielanalyse", ShowAnalysis, "nav"));
            list.Add(Btn("Spielhistorie", ShowHistory, "nav"));
            list.Add(Btn("Statistiken", ShowStats, "nav"));
            list.Add(Btn("Einstellungen", ShowSettings, "nav"));
            if (!Platform.IsWeb) list.Add(Btn("Beenden", App.Quit, "nav"));
            s.Add(list);
        }

        private static string DifficultyName(GameRecord r) { return r.Difficulty == "custom" ? "Eigene Stärke" : Difficulty.ById(r.Difficulty).Name; }

        // ---------- Einzelspieler ----------

        private void ShowSinglePlayer()
        {
            var p = OpenPage("Einzelspieler", ShowMenu);
            var set = _app.Settings;
            string opponent = "ai";
            var ai = new VisualElement();
            p.Add(Chips(new[] { Opt("ai", "Gegen Computer"), Opt("local", "Zu zweit am Gerät") }, opponent, v => { opponent = v; ai.EnableInClassList("hidden", v != "ai"); }));
            ai.Add(Text("Spielstärke", "section"));
            var description = Text("", "text", "muted", "small");
            var custom = new VisualElement();
            Action<string> pick = id =>
            {
                set.LastDifficulty = id;
                custom.Clear();
                description.text = id == "custom" ? "Du bestimmst Können, Suchtiefe und Bedenkzeit." : Difficulty.ById(id).Description;
                if (id != "custom") return;
                custom.Add(Range("Können (Skill Level)", 0, 20, set.SkillLevel, v => Mathf.RoundToInt(v).ToString(), v => set.SkillLevel = Mathf.RoundToInt(v)));
                custom.Add(Range("Suchtiefe in Halbzügen", 1, 24, set.SearchDepth, v => Mathf.RoundToInt(v).ToString(), v => set.SearchDepth = Mathf.RoundToInt(v)));
                custom.Add(Range("Bedenkzeit pro Zug", 1, 20, set.ThinkSeconds, v => Mathf.RoundToInt(v) + " s", v => set.ThinkSeconds = Mathf.RoundToInt(v)));
            };
            var levels = new List<KeyValuePair<string, string>>();
            foreach (var d in Difficulty.All) levels.Add(Opt(d.Id, d.Name));
            levels.Add(Opt("custom", "Eigene"));
            ai.Add(Chips(levels, set.LastDifficulty, pick));
            ai.Add(description); ai.Add(custom);
            pick(set.LastDifficulty);
            ai.Add(Text("Deine Farbe", "section"));
            ai.Add(ColorPicker(set.LastColor, c => set.LastColor = c));
            p.Add(ai);
            p.Add(Text("Bedenkzeit", "section"));
            p.Add(TimePicker(new TimeControl(set.LastBase, set.LastIncrement), true, tc => { set.LastBase = tc.BaseSeconds; set.LastIncrement = tc.IncrementSeconds; }));
            var start = Btn("Partie starten", () =>
            {
                _app.SaveSettings();
                var r = _app.NewRecord(opponent, set.LastColor, new TimeControl(set.LastBase, set.LastIncrement));
                if (opponent == "ai") { r.Difficulty = set.LastDifficulty; r.SkillLevel = set.SkillLevel; r.SearchDepth = set.SearchDepth; r.ThinkMs = set.ThinkSeconds * 1000; }
                _app.StartLocal(r);
            }, "primary");
            start.style.marginTop = 16;
            p.parent.Add(start);
        }

        // ---------- Anmeldung ----------

        /// <summary>Stellt sicher, dass ein Konto oder Gastzugang besteht, und zeigt dann den eigentlichen Bildschirm.</summary>
        private void NeedAccount(string title, Action ready)
        {
            if (_app.Api.SignedIn) { _app.ConnectOnline(); ready(); return; }
            var p = OpenPage(title, ShowMenu);
            p.Add(Text("Verbinde mit dem Server …", "text", "muted"));
            _app.Api.Resume(() => { if (p.panel != null) { _app.ConnectOnline(); ready(); } }, e => { if (p.panel != null) ShowSignIn(title, ready, e); });
        }

        private void ShowSignIn(string title, Action ready, string error)
        {
            var p = OpenPage(title, ShowMenu);
            var message = Text(error ?? "", "error");
            Action done = () => { if (p.panel == null) return; _app.ConnectOnline(); ready(); };
            Action<string> fail = e => { message.text = e ?? ""; };
            p.Add(message);
            p.Add(Text("Als Gast spielen", "section"));
            p.Add(Text("Sofort loslegen, ohne Wertung und Freundesliste.", "text", "muted", "small"));
            var guest = Field("Name", _app.Settings.PlayerName, false, 20);
            p.Add(guest);
            p.Add(Btn("Als Gast spielen", () => { _app.Settings.PlayerName = guest.value.Trim().Length > 0 ? guest.value.Trim() : "Gast"; _app.Api.Guest(_app.Settings.PlayerName, done, fail); }, "primary"));
            p.Add(Text("Mit Konto", "section"));
            var user = Field("Benutzername", "", false, 20);
            var password = Field("Passwort", "", true, 128);
            p.Add(user); p.Add(password);
            var row = Box("row");
            row.Add(Btn("Anmelden", () => _app.Api.Login(user.value.Trim(), password.value, done, fail), "flex"));
            row.Add(Btn("Konto erstellen", () => _app.Api.Register(user.value.Trim(), password.value, done, fail), "flex", "last"));
            p.Add(row);
            if (!Platform.IsWeb) p.Add(Text("Server: " + _app.Api.BaseUrl + " (änderbar in den Einstellungen)", "text", "muted", "small"));
        }

        private VisualElement ConnectionLine(NetworkSession session)
        {
            var row = Box("row");
            var dot = Box("dot");
            var label = Text("", "small", "muted");
            row.Add(dot); row.Add(label);
            Action update = () =>
            {
                var state = session == null ? ChessMaster.GameClient.ConnectionState.Offline : session.Connection.State;
                dot.EnableInClassList("on", state == ChessMaster.GameClient.ConnectionState.Online);
                label.text = state == ChessMaster.GameClient.ConnectionState.Online ? "Verbunden als " + session.Connection.Me.Name
                    : state == ChessMaster.GameClient.ConnectionState.Offline ? "Nicht verbunden" : "Verbindung wird aufgebaut …";
            };
            row.schedule.Execute(update).Every(300);
            update();
            return row;
        }

        // ---------- Online ----------

        private bool _queued, _wasOnline;
        private QueueJoin _queueRequest;
        private Action _onlineRefresh;
        private string _roomCode;

        private void ShowOnline() { NeedAccount("Online spielen", ShowLobby); }

        private void ShowLobby()
        {
            var p = OpenPage("Online spielen", () => { LeaveQueue(); ShowMenu(); });
            var user = _app.Api.User;
            p.Add(ConnectionLine(_app.Online));
            p.Add(Text("Bedenkzeit", "section"));
            var tc = _app.Settings.LastBase > 0 ? new TimeControl(_app.Settings.LastBase, _app.Settings.LastIncrement) : new TimeControl(300, 0);
            bool rated = !user.IsGuest;
            p.Add(TimePicker(tc, false, v => tc = v));
            if (user.IsGuest) p.Add(Text("Als Gast spielst du ungewertet. Mit einem Konto erhältst du eine Wertungszahl.", "text", "muted", "small"));
            else p.Add(Switch("Gewertete Partie", rated, v => rated = v));
            var search = Btn("Gegner suchen", () => { }, "primary");
            var waiting = Text("", "text", "muted");
            float since = 0;
            Action refresh = () => { search.text = _queued ? "Suche abbrechen" : "Gegner suchen"; search.EnableInClassList("primary", !_queued); if (!_queued) waiting.text = ""; };
            search.clicked += () =>
            {
                if (_queued) { LeaveQueue(); refresh(); return; }
                if (_app.ConnectOnline().Connection.State != ChessMaster.GameClient.ConnectionState.Online) { Toast("Noch keine Verbindung zum Server.", true); return; }
                since = Time.unscaledTime;
                _queueRequest = new QueueJoin { TimeControl = tc, Rated = rated };
                _app.Online.Connection.Send(_queueRequest);
            };
            _onlineRefresh = refresh;
            _onUpdate = () => { if (_queued) { int sec = (int)(Time.unscaledTime - since); waiting.text = "Gegner wird gesucht … " + sec / 60 + ":" + (sec % 60).ToString("00"); } };
            p.Add(search); p.Add(waiting);
            refresh();
            p.Add(Text("Mehr", "section"));
            p.Add(Btn("Private Partie mit Code", ShowFriends));
            p.Add(Btn("Rangliste", ShowLeaderboard));
            p.Add(Btn("Mein Profil", ShowProfile));
        }

        private void LeaveQueue()
        {
            if (_queued && _app.Online != null) _app.Online.Connection.Send(new QueueLeave());
            _queued = false;
        }

        private void ShowLeaderboard()
        {
            var p = OpenPage("Rangliste", ShowLobby);
            var list = new VisualElement();
            Action<string> load = category =>
            {
                list.Clear();
                list.Add(Text("Wird geladen …", "text", "muted"));
                _app.Api.Leaderboard(category, leaders =>
                {
                    list.Clear();
                    if (leaders == null || leaders.Count == 0) { list.Add(Text("Hier steht noch niemand. Spiele eine gewertete Partie und mach den Anfang.", "text", "muted")); return; }
                    foreach (var l in leaders)
                    {
                        var row = Box("item");
                        row.Add(Text(l.Rank + ".", "tag")); row.Add(Avatar(l.Avatar)); row.Add(Text(l.Username, "grow"));
                        var right = new VisualElement();
                        right.Add(Text(l.Rating.ToString(), "strong")); right.Add(Text(l.Games + (l.Games == 1 ? " Partie" : " Partien"), "small", "muted"));
                        row.Add(right);
                        list.Add(row);
                    }
                }, e => { list.Clear(); list.Add(Text(e, "error")); });
            };
            p.Add(Chips(new[] { Opt("bullet", "Bullet"), Opt("blitz", "Blitz"), Opt("rapid", "Schnellschach") }, "blitz", load));
            p.Add(list);
            load("blitz");
        }

        private static readonly string[] AvatarIds = { "w_pawn", "w_knight", "w_bishop", "w_rook", "w_queen", "w_king", "b_pawn", "b_knight", "b_bishop", "b_rook", "b_queen", "b_king" };

        private VisualElement Avatar(string id)
        {
            var e = Box("avatar");
            int i = Mathf.Max(0, Array.IndexOf(AvatarIds, id));
            e.style.backgroundImage = (i < 6 ? _app.Assets.WhiteIcons : _app.Assets.BlackIcons)[i % 6];
            return e;
        }

        private void ShowProfile()
        {
            var p = OpenPage("Mein Profil", ShowLobby);
            p.Add(Text("Wird geladen …", "text", "muted"));
            _app.Api.Me(user =>
            {
                p.Clear();
                var head = Box("row");
                head.Add(Avatar(user.Avatar)); head.Add(Text(user.Username + (user.IsGuest ? " (Gast)" : ""), "strong"));
                p.Add(head);
                if (!user.IsGuest)
                {
                    p.Add(Text("Profilbild", "section"));
                    var grid = Box("wrap");
                    foreach (string id in AvatarIds)
                    {
                        string avatar = id;
                        var a = Avatar(id);
                        a.AddToClassList("pick");
                        if (user.Avatar == id) a.AddToClassList("on");
                        a.RegisterCallback<ClickEvent>(_ => _app.Api.SetAvatar(avatar, ShowProfile, e => Toast(e, true)));
                        grid.Add(a);
                    }
                    p.Add(grid);
                }
                p.Add(Text("Wertung", "section"));
                bool any = false;
                foreach (var r in user.Ratings)
                {
                    any = true;
                    var row = Box("item");
                    var left = Box("grow");
                    left.Add(Text(Texts.Category(r.Key))); left.Add(Text(r.Value.Wins + (r.Value.Wins == 1 ? " Sieg, " : " Siege, ") + r.Value.Draws + " Remis, " + r.Value.Losses + (r.Value.Losses == 1 ? " Niederlage" : " Niederlagen"), "small", "muted"));
                    row.Add(left); row.Add(Text(r.Value.Rating.ToString(), "strong"));
                    p.Add(row);
                }
                if (!any) p.Add(Text("Noch keine gewerteten Partien.", "text", "muted"));
                p.Add(Text("Letzte Online-Partien", "section"));
                var games = new VisualElement();
                p.Add(games);
                _app.Api.MyGames(1, list => FillOnlineGames(games, list, user.Id), e => games.Add(Text(e, "error")));
                var signOut = Btn("Abmelden", () => { _app.DisconnectOnline(); _app.Api.SignOut(); ShowMenu(); }, "danger");
                signOut.style.marginTop = 20;
                p.Add(signOut);
            }, e => { p.Clear(); p.Add(Text(e, "error")); });
        }

        private void FillOnlineGames(VisualElement box, List<ApiGame> list, string me)
        {
            if (list == null || list.Count == 0) { box.Add(Text("Noch keine Online-Partien.", "text", "muted")); return; }
            foreach (var g in list)
            {
                bool white = g.WhiteId == me;
                double? score = g.Result == "*" ? (double?)null : g.Result == "1/2-1/2" ? 0.5 : (g.Result == "1-0") == white ? 1 : 0;
                string id = g.Id;
                box.Add(GameRow(score, white ? g.Black : g.White, Texts.Category(g.Category) + " · " + Texts.Reason(g.Reason) + (g.RatingDelta.HasValue ? " · " + (g.RatingDelta >= 0 ? "+" : "") + g.RatingDelta : ""), () =>
                    _app.Api.Game(id, full =>
                    {
                        var parts = full.TimeControl.Split('+');
                        ShowReview(new GameRecord
                        {
                            Id = full.Id, Mode = "online", White = full.White, Black = full.Black, Moves = full.Moves, Result = full.Result, Reason = full.Reason, StartedAt = full.StartedAt,
                            PlayerColor = full.BlackId == me ? Colors.Black : Colors.White, BaseSeconds = int.Parse(parts[0]), IncrementSeconds = int.Parse(parts[1])
                        }, ShowProfile);
                    }, e => Toast(e, true)), null));
            }
        }

        private VisualElement GameRow(double? score, string title, string detail, Action open, Action delete)
        {
            var row = Box("item");
            row.Add(Text(!score.HasValue ? "–" : score == 1 ? "1" : score == 0 ? "0" : "½", "tag", !score.HasValue ? "draw" : score == 1 ? "win" : score == 0 ? "loss" : "draw"));
            var middle = Box("grow");
            var t = Text(title); t.style.whiteSpace = WhiteSpace.Normal;
            var d = Text(detail, "small", "muted"); d.style.whiteSpace = WhiteSpace.Normal;
            middle.Add(t); middle.Add(d);
            row.Add(middle);
            if (open != null) row.Add(Btn("Ansehen", open, "slim"));
            if (delete != null) row.Add(Btn("Löschen", delete, "slim", "danger"));
            return row;
        }

        // ---------- Freunde ----------

        private void ShowFriends() { NeedAccount("Mit Freunden spielen", ShowFriendsPage); }

        private void ShowFriendsPage()
        {
            var p = OpenPage("Mit Freunden spielen", () => { CancelRoom(); ShowMenu(); });
            p.Add(ConnectionLine(_app.Online));
            var tc = new TimeControl(600, 0);
            string color = Colors.Random;
            p.Add(Text("Partie mit Code eröffnen", "section"));
            p.Add(TimePicker(tc, true, v => tc = v));
            p.Add(ColorPicker(color, c => color = c));
            var room = new VisualElement();
            Action refresh = () =>
            {
                room.Clear();
                if (_roomCode == null) { room.Add(Btn("Code erstellen", () => _app.ConnectOnline().Connection.Send(new RoomCreate { TimeControl = tc, Color = color, Private = true }), "primary")); return; }
                ShowCode(room, "Schicke diesen Code deinem Gegner. Die Partie beginnt, sobald er ihn eingibt.", _roomCode);
                room.Add(Btn("Code zurückziehen", CancelRoom));
            };
            _onlineRefresh = refresh;
            refresh();
            p.Add(room);
            p.Add(Text("Mit Code beitreten", "section"));
            var code = Field("Einladungscode", "", false, 6);
            p.Add(code);
            p.Add(Btn("Beitreten", () => { if (code.value.Trim().Length > 0) _app.ConnectOnline().Connection.Send(new RoomJoin { Code = code.value.Trim() }); }));

            p.Add(Text("Freunde", "section"));
            if (_app.Api.User.IsGuest) { p.Add(Text("Für die Freundesliste brauchst du ein Konto. Melde dich im Profil ab und erstelle eines.", "text", "muted")); return; }
            var friends = Box("friends");
            Action load = null;
            load = () => _app.Api.Friends(list =>
            {
                friends.Clear();
                if (list == null || list.Count == 0) friends.Add(Text("Noch keine Freunde. Füge jemanden über den Benutzernamen hinzu.", "text", "muted"));
                else foreach (var f in list) friends.Add(FriendRow(f, () => tc, () => color, load));
            }, e => { friends.Clear(); friends.Add(Text(e, "error")); });
            p.Add(friends);
            var name = Field("Benutzername", "", false, 20);
            p.Add(name);
            p.Add(Btn("Freund hinzufügen", () => _app.Api.AddFriend(name.value.Trim(), () => { name.value = ""; Toast("Anfrage gesendet"); load(); }, e => Toast(e, true))));
            load();
            friends.schedule.Execute(load).Every(10000);
        }

        private VisualElement FriendRow(ApiFriend f, Func<TimeControl> tc, Func<string> color, Action reload)
        {
            var row = Box("item");
            row.Add(Avatar(f.Avatar));
            var middle = Box("grow");
            middle.Add(Text(f.Username));
            middle.Add(Text(f.Status == "incoming" ? "Freundschaftsanfrage" : f.Status == "outgoing" ? "Anfrage gesendet" : f.Online ? "Online · " + f.Rating : "Offline · " + f.Rating, "small", "muted"));
            row.Add(middle);
            if (f.Status == "incoming") row.Add(Btn("Annehmen", () => _app.Api.AcceptFriend(f.Id, reload, e => Toast(e, true)), "slim", "primary"));
            else if (f.Status == "friend" && f.Online) row.Add(Btn("Einladen", () => _app.ConnectOnline().Connection.Send(new InviteSend { ToPlayerId = f.Id, TimeControl = tc(), Color = color() }), "slim", "primary"));
            row.Add(Btn("Entfernen", () => Confirm("Freund entfernen?", f.Username + " wird aus deiner Liste entfernt.", "Entfernen", () => _app.Api.RemoveFriend(f.Id, reload, e => Toast(e, true))), "slim"));
            return row;
        }

        private void ShowCode(VisualElement box, string text, string code)
        {
            box.Add(Text(text, "text", "muted"));
            var row = Box("row", "between");
            row.Add(Text(code, "code"));
            row.Add(Btn("Kopieren", () => { Platform.Copy(code); Toast("Code kopiert"); }, "slim"));
            box.Add(row);
        }

        private void CancelRoom()
        {
            if (_roomCode != null && _app.Online != null) _app.Online.Connection.Send(new RoomCancel());
            _roomCode = null;
            _onlineRefresh?.Invoke();
        }

        // ---------- LAN ----------

        private ChessMaster.Lan.LanBrowser _browser;
        private Action _lanConnected;
        private string _lanCode;
        private RoomCreate _lanRoom;
        private Action _lanRefresh;
        private Queue<string> _lanTry;

        private void LeaveLan()
        {
            if (_browser != null) { _browser.Dispose(); _browser = null; }
            _lanCode = null; _lanRoom = null; _lanTry = null; _lanConnected = null; _lanRefresh = null;
        }

        private void ShowLan()
        {
            var p = OpenPage("LAN spielen", () => { LeaveLan(); _app.CloseLan(); ShowMenu(); });
            var name = Field("Dein Name", _app.Settings.PlayerName, false, 20);
            name.RegisterValueChangedCallback(e => { _app.Settings.PlayerName = e.newValue; _app.SaveSettings(); });
            p.Add(name);
            if (Platform.IsWeb)
            {
                p.Add(Text("Browser dürfen im lokalen Netz weder suchen noch Partien eröffnen. Lass jemanden mit der Windows- oder Linux-Version eine Partie eröffnen und gib hier die angezeigte Adresse ein.", "text", "muted", "small"));
                if (Application.absoluteURL.StartsWith("https", StringComparison.OrdinalIgnoreCase)) p.Add(Text("Diese Seite wurde über HTTPS geladen. Browser blockieren dann LAN-Verbindungen; öffne die Seite dafür über http://.", "error"));
            }
            else AddLanHosting(p);

            p.Add(Text("Mit Adresse beitreten", "section"));
            var address = Field("Adresse, zum Beispiel 192.168.1.20:" + ProtocolInfo.DefaultLanPort, "", false, 64);
            var code = Field("Einladungscode (nur bei privaten Partien)", "", false, 6);
            p.Add(address); p.Add(code);
            p.Add(Btn("Beitreten", () =>
            {
                string url = LanUrl(address.value);
                if (url == null) { Toast("Diese Adresse ist ungültig. Beispiel: 192.168.1.20:" + ProtocolInfo.DefaultLanPort, true); return; }
                JoinLan(url, code.value);
            }));
        }

        private void AddLanHosting(VisualElement p)
        {
            p.Add(Text("Partie eröffnen", "section"));
            var host = new VisualElement();
            var tc = new TimeControl(600, 0); string color = Colors.Random; bool isPrivate = false;
            Action refresh = () =>
            {
                host.Clear();
                if (_lanCode == null)
                {
                    host.Add(TimePicker(tc, true, v => tc = v));
                    host.Add(ColorPicker(color, c => color = c));
                    host.Add(Switch("Privat (Beitritt nur mit Code)", isPrivate, v => isPrivate = v));
                    host.Add(Btn("Partie eröffnen", () =>
                    {
                        try { _app.HostLan(); }
                        catch (System.Net.Sockets.SocketException e) { Toast("Der LAN-Host konnte nicht starten: " + e.Message, true); return; }
                        _lanRoom = new RoomCreate { TimeControl = tc, Color = color, Private = isPrivate };
                        _lanConnected = () => _app.Lan.Connection.Send(_lanRoom);
                    }, "primary"));
                    return;
                }
                if (_lanRoom.Private) ShowCode(host, "Warte auf Mitspieler. Der Beitritt ist nur mit diesem Code möglich.", _lanCode);
                else host.Add(Text("Warte auf Mitspieler. Deine Partie erscheint bei allen im selben Netz automatisch.", "text"));
                host.Add(Text("Direkte Adresse: " + string.Join(" oder ", _app.LanHost.Addresses.ToArray()), "text", "muted", "small"));
                host.Add(Btn("Partie schließen", () => { _lanCode = null; _app.CloseLan(); _lanRefresh?.Invoke(); }));
            };
            _lanRefresh = refresh;
            refresh();
            p.Add(host);

            p.Add(Text("Gefundene Partien", "section"));
            var found = new VisualElement();
            p.Add(found);
            string shown = null;
            try { if (_browser == null) _browser = new ChessMaster.Lan.LanBrowser(); }
            catch (System.Net.Sockets.SocketException e) { found.Add(Text("Die automatische Suche ist nicht möglich (" + e.Message + "). Nutze die direkte Adresse.", "error")); return; }
            Action update = () =>
            {
                if (_browser == null) return;
                var list = _browser.Services.FindAll(s => _app.LanHost == null || s.Port != _app.LanHost.Port || !_app.LanHost.Addresses.Contains(s.Address + ":" + s.Port));
                string key = string.Join("|", list.ConvertAll(s => s.Id + s.Address).ToArray());
                if (key == shown) return;
                shown = key;
                found.Clear();
                if (list.Count == 0) found.Add(Text("Suche im lokalen Netz …", "text", "muted"));
                foreach (var s in list)
                {
                    var service = s;
                    var row = Box("item");
                    var middle = Box("grow");
                    middle.Add(Text(s.Get("name") ?? "Unbekannt"));
                    var parts = (s.Get("tc") ?? "0+0").Split('+');
                    int b, i;
                    var time = parts.Length == 2 && int.TryParse(parts[0], out b) && int.TryParse(parts[1], out i) ? new TimeControl(b, i) : new TimeControl(0, 0);
                    bool locked = s.Get("private") == "1";
                    middle.Add(Text((time.Unlimited ? "Ohne Uhr" : time.Display()) + (locked ? " · privat" : ""), "small", "muted"));
                    row.Add(middle);
                    row.Add(Btn("Beitreten", () => { if (locked) AskCode(c => JoinLan(service.Url, c)); else JoinLan(service.Url, ""); }, "slim", "primary"));
                    found.Add(row);
                }
            };
            update();
            found.schedule.Execute(update).Every(500);

            var byCode = Btn("Mit Code im Netz suchen", () => AskCode(c =>
            {
                // Der Code wird jeder gefundenen Partie vorgelegt; nur der passende Host nimmt ihn an.
                _lanTry = new Queue<string>(_browser.Services.ConvertAll(s => s.Url));
                TryNextHost(c);
            }));
            byCode.style.marginTop = 8;
            p.Add(byCode);
        }

        private void TryNextHost(string code)
        {
            if (_lanTry == null || _lanTry.Count == 0) { _lanTry = null; Toast("Zu diesem Code wurde im Netz keine Partie gefunden.", true); return; }
            string url = _lanTry.Dequeue();
            _lanConnected = () => _app.Lan.Connection.Send(new RoomJoin { Code = code });
            _lanNext = () => TryNextHost(code);
            _app.ConnectLan(url);
        }
        private Action _lanNext;

        private void AskCode(Action<string> done)
        {
            var d = Dialog("Einladungscode");
            var f = Field("Sechs Zeichen", "", false, 6);
            d.Add(f);
            d.Add(Btn("Beitreten", () => { string c = f.value.Trim(); if (c.Length == 0) return; CloseDialog(); done(c); }, "primary"));
            f.schedule.Execute(() => f.Focus()).ExecuteLater(50);
        }

        public static string LanUrl(string address)
        {
            string a = (address ?? "").Trim();
            if (a.StartsWith("ws://", StringComparison.OrdinalIgnoreCase)) a = a.Substring(5);
            a = a.TrimEnd('/');
            if (a.EndsWith(ProtocolInfo.WebSocketPath)) a = a.Substring(0, a.Length - ProtocolInfo.WebSocketPath.Length);
            if (a.Length == 0) return null;
            if (a.IndexOf(':') < 0) a += ":" + ProtocolInfo.DefaultLanPort;
            Uri uri;
            return Uri.TryCreate("ws://" + a + ProtocolInfo.WebSocketPath, UriKind.Absolute, out uri) && uri.Port > 0 ? uri.ToString() : null;
        }

        public void JoinLan(string url, string code)
        {
            _lanTry = null; _lanNext = null; _lanCode = null;
            _app.CloseLan();
            _lanConnected = () => _app.Lan.Connection.Send(new RoomJoin { Code = code ?? "" });
            _app.ConnectLan(url);
            Toast("Verbinde …");
        }

        // ---------- Netzwerkereignisse ----------

        public void OnNetworkChanged()
        {
            bool online = _app.Online != null && _app.Online.Connection.State == ChessMaster.GameClient.ConnectionState.Online;
            if (online && !_wasOnline)
            {
                // Der Server vergisst Warteschlange und Raeume beim Trennen.
                if (_queued && _queueRequest != null) _app.Online.Connection.Send(_queueRequest);
                if (_roomCode != null) { _roomCode = null; Toast("Die Verbindung war unterbrochen. Erstelle bitte einen neuen Code.", true); _onlineRefresh?.Invoke(); }
            }
            _wasOnline = online;
            if (_lanConnected != null && _app.Lan != null && _app.Lan.Connection.State == ChessMaster.GameClient.ConnectionState.Online) { var c = _lanConnected; _lanConnected = null; c(); }
        }

        public void OnNetworkEnded(bool lan, string code)
        {
            if (code == null) return;
            if (lan && _lanNext != null) { var n = _lanNext; _lanNext = null; n(); return; }
            Toast(Texts.Error(code), true);
            _queued = false; _roomCode = null;
            _onlineRefresh?.Invoke();
            var match = _app.Match as NetworkMatch;
            if (match != null && !match.IsOver && (match.Record.Mode == "lan") == lan) { _app.LeaveMatch(); ShowMenu(); }
        }

        public void OnLanMessage(Message m)
        {
            var room = m as RoomCreated;
            if (room != null)
            {
                _lanCode = room.Code;
                if (_app.LanHost != null) _app.LanHost.Advertise(_app.Settings.PlayerName, room.TimeControl, room.Private);
                _lanRefresh?.Invoke();
                return;
            }
            var error = m as ErrorMessage;
            if (error == null) return;
            if (error.Code == ErrorCodes.RoomNotFound && _lanNext != null) { var n = _lanNext; _lanNext = null; n(); return; }
            Toast(Texts.Error(error.Code), true);
        }

        public void OnOnlineMessage(Message m)
        {
            if (m is QueueStatus) { _queued = ((QueueStatus)m).Queued; _onlineRefresh?.Invoke(); }
            else if (m is RoomCreated) { _roomCode = ((RoomCreated)m).Code; _onlineRefresh?.Invoke(); }
            else if (m is RoomClosed) { _roomCode = null; _onlineRefresh?.Invoke(); }
            else if (m is InviteReceived) ShowInvite((InviteReceived)m);
            else if (m is InviteResult)
            {
                string status = ((InviteResult)m).Status;
                Toast(status == InviteResult.Sent ? "Einladung gesendet" : status == InviteResult.Declined ? "Deine Einladung wurde abgelehnt." : "Die Einladung ist abgelaufen.");
            }
            else if (m is ErrorMessage) Toast(Texts.Error(((ErrorMessage)m).Code), true);
        }

        private void ShowInvite(InviteReceived i)
        {
            _app.PlaySound("check");
            var d = Dialog(i.From.Name + " lädt dich ein", false);
            string time = i.TimeControl.Unlimited ? "ohne Uhr" : i.TimeControl.Display();
            d.Add(Text("Partie " + time + ", du spielst " + (i.Color == Colors.White ? "Weiß" : i.Color == Colors.Black ? "Schwarz" : "eine zufällige Farbe") + ".", "text", "muted"));
            var row = Box("row");
            row.Add(Btn("Ablehnen", () => { CloseDialog(); _app.Online.Connection.Send(new InviteReply { InviteId = i.InviteId, Accept = false }); }, "flex"));
            row.Add(Btn("Annehmen", () =>
            {
                CloseDialog();
                if (_app.Match is LocalMatch) _app.LeaveMatch(); // bleibt gespeichert
                _app.Online.Connection.Send(new InviteReply { InviteId = i.InviteId, Accept = true });
            }, "flex", "primary", "last"));
            d.Add(row);
        }

        /// <summary>Beim Partiebeginn aufraeumen, damit keine alte Lobby weiterlebt.</summary>
        public void OnMatchStarted() { _queued = false; _roomCode = null; _onlineRefresh = null; LeaveLan(); }

        // ---------- Historie, Analyse, Statistik ----------

        private void ShowHistory() { FillHistory("Spielhistorie", g => ShowReview(g, ShowHistory), true); }

        private void FillHistory(string title, Action<GameRecord> open, bool manage)
        {
            var p = OpenPage(title, ShowMenu);
            var games = Storage.Games.FindAll(g => g.Moves.Count > 0);
            if (games.Count == 0) { p.Add(Text("Hier erscheinen deine Partien, sobald du gespielt hast.", "text", "muted")); return; }
            foreach (var g in games)
            {
                var game = g;
                string mode = g.Mode == "ai" ? DifficultyName(g) : g.Mode == "lan" ? "LAN" : g.Mode == "online" ? "Online" : "Zu zweit";
                string opponent = g.PlayerColor == null ? "Weiß – Schwarz" : g.PlayerColor == Colors.White ? g.Black : g.White;
                string detail = mode + " · " + (g.Finished ? Texts.Reason(g.Reason) : "läuft noch") + " · " + g.StartedAt.ToLocalTime().ToString("d.M.yyyy");
                var row = GameRow(g.Score, opponent, detail, g.CanResume && manage ? (Action)(() => _app.StartLocal(game)) : () => open(game),
                    manage ? (Action)(() => Confirm("Partie löschen?", "Sie lässt sich nicht wiederherstellen.", "Löschen", () => { Storage.DeleteGame(game); ShowHistory(); })) : null);
                if (g.CanResume && manage) row.Q<Button>().text = "Fortsetzen";
                p.Add(row);
            }
        }

        private void ShowAnalysis()
        {
            FillHistory("Spielanalyse", g => ShowReview(g, ShowAnalysis, true), false);
            var s = _screens[0];
            var row = Box("row");
            row.style.marginTop = 10;
            row.Add(Btn("PGN oder FEN einfügen", () =>
            {
                string text = Platform.Paste("PGN oder FEN einfügen");
                GameRecord r;
                string error;
                if (TryImport(text, out r, out error)) ShowReview(r, ShowAnalysis, r.Moves.Count > 0); else Toast(error, true);
            }, "flex", "last", "primary"));
            s.Add(row);
        }

        public static bool TryImport(string text, out GameRecord record, out string error)
        {
            record = null; error = null;
            text = (text ?? "").Trim();
            if (text.Length == 0) { error = "Die Zwischenablage ist leer. Kopiere zuerst eine PGN oder FEN."; return false; }
            try
            {
                if (text.IndexOf('/') > 0 && text.Split(' ')[0].Split('/').Length == 8)
                {
                    var g = new ChessGame(text);
                    record = new GameRecord { Id = Guid.NewGuid().ToString("N"), Mode = "import", White = "Weiß", Black = "Schwarz", StartFen = g.StartFen, StartedAt = DateTime.UtcNow };
                    return true;
                }
                var pgn = Pgn.Read(text);
                record = new GameRecord
                {
                    Id = Guid.NewGuid().ToString("N"), Mode = "import", White = pgn.Tag("White"), Black = pgn.Tag("Black"), StartFen = pgn.Game.IsStandardStart ? null : pgn.Game.StartFen,
                    Moves = pgn.Game.UciMoves(), Result = pgn.Result, StartedAt = DateTime.UtcNow
                };
                return true;
            }
            catch (FormatException e) { error = "Das ist keine gültige PGN oder FEN: " + e.Message; return false; }
        }

        private void ShowStats()
        {
            var p = OpenPage("Statistiken", ShowMenu);
            var games = Storage.Games.FindAll(g => g.Score.HasValue);
            if (games.Count == 0) { p.Add(Text("Beende eine Partie, dann findest du hier deine Bilanz.", "text", "muted")); return; }
            p.Add(StatRow(games));
            p.Add(Text("Nach Gegner", "section"));
            var groups = new List<KeyValuePair<string, List<GameRecord>>>();
            foreach (var d in Difficulty.All) groups.Add(new KeyValuePair<string, List<GameRecord>>("Computer: " + d.Name, games.FindAll(g => g.Mode == "ai" && g.Difficulty == d.Id)));
            groups.Add(new KeyValuePair<string, List<GameRecord>>("Computer: Eigene Stärke", games.FindAll(g => g.Mode == "ai" && g.Difficulty == "custom")));
            groups.Add(new KeyValuePair<string, List<GameRecord>>("LAN", games.FindAll(g => g.Mode == "lan")));
            groups.Add(new KeyValuePair<string, List<GameRecord>>("Online", games.FindAll(g => g.Mode == "online")));
            foreach (var g in groups)
            {
                if (g.Value.Count == 0) continue;
                var row = Box("item");
                row.Add(Text(g.Key, "grow"));
                int w = g.Value.FindAll(x => x.Score == 1).Count, l = g.Value.FindAll(x => x.Score == 0).Count;
                row.Add(Text(w + " / " + (g.Value.Count - w - l) + " / " + l, "strong"));
                p.Add(row);
            }
            p.Add(Text("Siege / Remis / Niederlagen", "text", "small", "muted"));
            p.Add(Text("Nach Farbe", "section"));
            p.Add(Text("Mit Weiß " + Percent(games.FindAll(g => g.PlayerColor == Colors.White)) + ", mit Schwarz " + Percent(games.FindAll(g => g.PlayerColor == Colors.Black)) + " der möglichen Punkte.", "text"));
        }

        private static string Percent(List<GameRecord> games)
        {
            if (games.Count == 0) return "–";
            double sum = 0;
            foreach (var g in games) sum += g.Score.Value;
            return Math.Round(100 * sum / games.Count) + " %";
        }

        private VisualElement StatRow(List<GameRecord> games)
        {
            var row = Box("wrap");
            Action<string, string> add = (v, l) => { var s = Box("stat"); s.Add(Text(v, "value")); s.Add(Text(l, "small", "muted")); row.Add(s); };
            add(games.Count.ToString(), "Partien");
            add(games.FindAll(g => g.Score == 1).Count.ToString(), "Siege");
            add(games.FindAll(g => g.Score == 0.5).Count.ToString(), "Remis");
            add(games.FindAll(g => g.Score == 0).Count.ToString(), "Niederlagen");
            return row;
        }

        // ---------- Einstellungen ----------

        private void ShowSettings()
        {
            var p = OpenPage("Einstellungen", ShowMenu);
            FillSettings(p, true);
        }

        private void ShowSettingsDialog(Action closed)
        {
            var d = Dialog("Einstellungen");
            _dialogClosed = closed;
            var scroll = With(new ScrollView { horizontalScrollerVisibility = ScrollerVisibility.Hidden }, "list");
            FillSettings(scroll, false);
            d.Add(scroll);
            var b = Btn("Fertig", CloseDialog, "primary", "last");
            b.style.marginTop = 10;
            d.Add(b);
        }

        private void FillSettings(VisualElement p, bool all)
        {
            var s = _app.Settings;
            Action apply = () => { _app.SaveSettings(); _app.ApplySettings(); };
            p.Add(Text("Brett", "section"));
            var themes = new List<KeyValuePair<string, string>>();
            foreach (var t in _app.Assets.Themes) themes.Add(Opt(t.Id, t.DisplayName));
            p.Add(Chips(themes, s.Theme, v => { s.Theme = v; apply(); }));
            p.Add(Text("Figuren", "section"));
            p.Add(Chips(new[] { Opt("auto", "Passend zum Brett"), Opt("Staunton", "Staunton"), Opt("Modern", "Modern") }, s.PieceSet, v => { s.PieceSet = v; apply(); }));
            p.Add(Text("Darstellung", "section"));
            p.Add(Switch("2D-Ansicht", s.View2D, v => { s.View2D = v; apply(); }));
            p.Add(Switch("Mögliche Züge zeigen", s.ShowLegalMoves, v => { s.ShowLegalMoves = v; apply(); }));
            p.Add(Switch("Koordinaten", s.ShowCoordinates, v => { s.ShowCoordinates = v; apply(); }));
            p.Add(Switch("Immer in Dame umwandeln", s.AutoQueen, v => { s.AutoQueen = v; apply(); }));
            if (!Platform.IsWeb) p.Add(Switch("Vollbild", s.Fullscreen, v => { s.Fullscreen = v; apply(); }));
            p.Add(Text("Grafikqualität", "section"));
            p.Add(Chips(new[] { Opt(0, "Niedrig"), Opt(1, "Mittel"), Opt(2, "Hoch") }, s.Quality, v => { s.Quality = v; apply(); }));
            p.Add(Range("Animationstempo", .5f, 3, s.AnimationSpeed, v => v.ToString("0.0") + "×", v => { s.AnimationSpeed = v; _app.Board.Speed = v; _app.SaveSettings(); }));
            p.Add(Range("Lautstärke", 0, 1, s.Volume, v => Mathf.RoundToInt(v * 100) + " %", v => { s.Volume = v; AudioListener.volume = v; _app.SaveSettings(); }));
            if (!all) return;
            p.Add(Text("Profil", "section"));
            var name = Field("Spielername für lokale und LAN-Partien", s.PlayerName, false, 20);
            name.RegisterValueChangedCallback(e => { s.PlayerName = e.newValue.Trim().Length == 0 ? "Spieler" : e.newValue.Trim(); _app.SaveSettings(); });
            p.Add(name);
            if (!Platform.IsWeb)
            {
                p.Add(Text("Server", "section"));
                var url = Field("Adresse des Online-Servers", s.ServerUrl, false, 200);
                p.Add(url);
                p.Add(Btn("Adresse übernehmen", () =>
                {
                    Uri u;
                    if (!Uri.TryCreate(url.value.Trim(), UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")) { Toast("Die Adresse muss mit http:// oder https:// beginnen.", true); return; }
                    _app.DisconnectOnline();
                    if (s.ServerUrl != url.value.Trim()) _app.Api.SignOut();
                    s.ServerUrl = url.value.Trim();
                    _app.SaveSettings();
                    Toast("Serveradresse gespeichert");
                }));
                p.Add(Text("Speicherort: " + Storage.Root, "text", "small", "muted"));
            }
        }
    }
}
