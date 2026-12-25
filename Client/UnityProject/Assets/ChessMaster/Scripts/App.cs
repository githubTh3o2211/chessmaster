using System;
using System.Collections.Generic;
using ChessMaster.ChessAI;
using ChessMaster.ChessCore;
using ChessMaster.Client.Data;
using ChessMaster.Lan;
using ChessMaster.Protocol;
using UnityEngine;
using UnityEngine.UIElements;

namespace ChessMaster.Client
{
    /// <summary>Einstiegspunkt: erzeugt die Dienste und verbindet Partie, Brett und Oberflaeche.</summary>
    public sealed class App : MonoBehaviour
    {
        public static App Instance { get; private set; }

        [SerializeField] private GameAssets _assets;
        [SerializeField] private Camera _camera;
        [SerializeField] private Light _keyLight;
        [SerializeField] private UIDocument _document;
        [SerializeField] private AudioSource _audio;

        private readonly Queue<Action> _afterAnimation = new Queue<Action>();

        public GameAssets Assets { get { return _assets; } }
        public Settings Settings { get; private set; }
        public BoardView Board { get; private set; }
        public CameraRig Rig { get; private set; }
        public EngineService Engine { get; private set; }
        public ApiClient Api { get; private set; }
        public UI.UiRoot Ui { get; private set; }
        public Match Match { get; private set; }
        public NetworkSession Online { get; private set; }
        public NetworkSession Lan { get; private set; }
        public LanHost LanHost { get; private set; }

        private void Awake()
        {
            Instance = this;
            Application.runInBackground = true;
            // Im Browser taktet requestAnimationFrame, auf dem Desktop die vertikale Synchronisation.
            Application.targetFrameRate = -1;
            Settings = Storage.Load<Settings>("settings.json") ?? new Settings { Quality = Platform.IsWeb ? 1 : 2 };
            if (string.IsNullOrEmpty(Settings.DeviceKey)) { Settings.DeviceKey = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"); SaveSettings(); }
            Engine = new EngineService();
            Api = new ApiClient(this, Settings);
            Rig = _camera.gameObject.AddComponent<CameraRig>();
            Rig.Init(_camera, _keyLight);
            Board = new GameObject("Brett").AddComponent<BoardView>();
            Board.Init(_assets, _camera, _keyLight);
            ApplySettings();
            Board.SetPosition(new ChessGame());
            Ui = new UI.UiRoot(this, _document);
            Ui.ShowMenu();
            Rig.Snap();
            AutoPilot.TryStart(this);
            ResumeOnline();
        }

        private void Update()
        {
            if (Online != null) Online.Update();
            if (Lan != null) Lan.Update();
            if (Match != null) Match.Update();
            if (!Board.Animating && _afterAnimation.Count > 0) _afterAnimation.Dequeue()();
            Ui.Update();
        }

        private void OnApplicationPause(bool paused) { if (paused && Match is LocalMatch) Match.Paused = true; }

        private void OnDestroy()
        {
            if (Match is LocalMatch) Match.Dispose();
            if (Online != null) Online.Dispose();
            CloseLan();
            if (Engine != null) Engine.Dispose();
        }

        // ---------- Einstellungen ----------

        public void SaveSettings() { Storage.Save("settings.json", Settings); }

        public void ApplySettings()
        {
            QualitySettings.SetQualityLevel(Mathf.Clamp(Settings.Quality, 0, QualitySettings.names.Length - 1), true);
            QualitySettings.vSyncCount = Platform.IsWeb ? 0 : 1;
            AudioListener.volume = Settings.Volume;
            Board.Speed = Mathf.Max(.25f, Settings.AnimationSpeed);
            Board.ApplyTheme(_assets.FindTheme(Settings.Theme), Settings.PieceSet, Settings.ShowCoordinates);
            Board.SetFlat(Settings.View2D);
            Rig.SetFlat(Settings.View2D);
            if (Application.isEditor || Platform.IsWeb) return;
            if (Settings.Fullscreen && !Screen.fullScreen) { var r = Screen.currentResolution; Screen.SetResolution(r.width, r.height, FullScreenMode.FullScreenWindow); }
            else if (!Settings.Fullscreen && Screen.fullScreen) Screen.SetResolution(1280, 800, FullScreenMode.Windowed);
        }

        public void PlaySound(string name)
        {
            var clip = _assets.Sound(name);
            if (clip != null) _audio.PlayOneShot(clip);
        }

        // ---------- Partien ----------

        public void StartLocal(GameRecord record)
        {
            var match = new LocalMatch(Engine, record);
            match.EngineError += e => Ui.Toast(e, true);
            Attach(match);
            match.Begin();
        }

        public GameRecord NewRecord(string mode, string color, TimeControl tc)
        {
            string me = Settings.PlayerName;
            if (color == Colors.Random) color = UnityEngine.Random.value < .5f ? Colors.White : Colors.Black;
            bool ai = mode == "ai", white = color != Colors.Black;
            string other = ai ? "Stockfish" : "Schwarz";
            return new GameRecord
            {
                Id = Guid.NewGuid().ToString("N"), Mode = mode, StartedAt = DateTime.UtcNow, PlayerColor = ai ? color : null,
                White = ai ? (white ? me : other) : "Weiß", Black = ai ? (white ? other : me) : "Schwarz",
                BaseSeconds = tc.BaseSeconds, IncrementSeconds = tc.IncrementSeconds, WhiteMs = tc.BaseSeconds * 1000L, BlackMs = tc.BaseSeconds * 1000L
            };
        }

        private void Attach(Match match)
        {
            if (Match != null && Match != match) Match.Dispose();
            _afterAnimation.Clear();
            Match = match;
            Board.SetViewSide(match.ViewSide);
            Board.SetPosition(match.Game);
            Rig.SetOrbit(false);
            Rig.SetSide(match.ViewSide);
            match.MovePlayed += r => { if (Match == match) Board.PlayMove(r, match.Game, Ui.LastMoveWasDragged, PlaySound); };
            match.PositionReset += () => { if (Match == match) Board.SetPosition(match.Game); };
            match.Ended += () => { if (Match == match) _afterAnimation.Enqueue(() => OnEnded(match)); };
            Ui.OnMatchStarted();
            RememberOnline(match.Record.Mode == "online" && !match.IsOver);
            Ui.ShowGame(match);
            PlaySound("start");
            if (match.IsOver) _afterAnimation.Enqueue(() => OnEnded(match));
        }

        private void OnEnded(Match match)
        {
            RememberOnline(false);
            Board.PlayEnding(match.Game, match.Result);
            bool draw = match.Result == "1/2-1/2" || match.Result == "*";
            bool won = match.Record.PlayerColor == null || (match.Result == "1-0") == (match.ViewSide == Side.White);
            PlaySound(draw ? "draw" : won ? "victory" : "defeat");
            Ui.ShowGameOver(match);
        }

        /// <summary>Verlaesst die Partie. Lokale Partien bleiben gespeichert, laufende Netzwerkpartien gelten als aufgegeben.</summary>
        public void LeaveMatch()
        {
            if (Match != null) Match.Dispose();
            Match = null;
            RememberOnline(false);
            _afterAnimation.Clear();
            Board.SetViewSide(Side.White);
            Board.SetPosition(new ChessGame());
            Rig.SetSide(Side.White);
        }

        // ---------- Netzwerk ----------

        /// <summary>Verbindet mit dem Internet-Dienst; vorherige Anmeldung ueber die REST-API erforderlich.</summary>
        public NetworkSession ConnectOnline()
        {
            if (Online == null)
            {
                Online = new NetworkSession(false);
                Online.MatchStarted += Attach;
                Online.MessageReceived += Ui.OnOnlineMessage;
                Online.Connection.StateChanged += _ => Ui.OnNetworkChanged();
                Online.Connection.Ended += code => Ui.OnNetworkEnded(false, code);
            }
            if (Online.Connection.State == ChessMaster.GameClient.ConnectionState.Offline)
                Online.Connection.Connect(Api.SocketUrl, () => Settings.Token, Settings.PlayerName);
            return Online;
        }

        private void RememberOnline(bool running)
        {
            if (Settings.OnlineGameRunning == running) return;
            Settings.OnlineGameRunning = running;
            SaveSettings();
        }

        /// <summary>Nach Neuladen oder Absturz ohne Umweg zurueck in die laufende Internetpartie.</summary>
        private void ResumeOnline()
        {
            if (!Settings.OnlineGameRunning || string.IsNullOrEmpty(Settings.Token)) return;
            RememberOnline(false);
            Ui.Toast("Deine laufende Partie wird fortgesetzt …");
            ConnectOnline();
        }

        public void DisconnectOnline() { if (Online != null) { Online.Dispose(); Online = null; } }

        public NetworkSession ConnectLan(string url)
        {
            if (Lan != null) Lan.Dispose();
            Lan = new NetworkSession(true);
            Lan.MatchStarted += m => { if (LanHost != null) LanHost.StopAdvertising(); Attach(m); };
            Lan.MessageReceived += Ui.OnLanMessage;
            Lan.Connection.StateChanged += _ => Ui.OnNetworkChanged();
            Lan.Connection.Ended += code => Ui.OnNetworkEnded(true, code);
            Lan.Connection.Connect(url, () => Settings.DeviceKey, Settings.PlayerName);
            return Lan;
        }

        public void HostLan()
        {
            CloseLan();
            LanHost = new LanHost(Settings.PlayerName);
            ConnectLan(LanHost.LocalUrl);
        }

        public void CloseLan()
        {
            if (Lan != null) { Lan.Dispose(); Lan = null; }
            if (LanHost != null) { LanHost.Dispose(); LanHost = null; }
        }

        public static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
