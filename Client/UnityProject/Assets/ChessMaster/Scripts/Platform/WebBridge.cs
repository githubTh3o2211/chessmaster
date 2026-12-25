using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using ChessMaster.ChessAI;
using ChessMaster.GameClient;
using UnityEngine;

namespace ChessMaster.Client
{
    /// <summary>Empfaengt Rueckrufe aus ChessMaster.jslib. Existiert nur im Browser-Build.</summary>
    public sealed class WebBridge : MonoBehaviour
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void CM_SocketOpen(int id, string url);
        [DllImport("__Internal")] private static extern void CM_SocketSend(int id, string text);
        [DllImport("__Internal")] private static extern void CM_SocketClose(int id);
        [DllImport("__Internal")] private static extern void CM_EngineStart(string url);
        [DllImport("__Internal")] private static extern void CM_EngineSend(string text);
        [DllImport("__Internal")] private static extern void CM_EngineStop();
        [DllImport("__Internal")] private static extern void CM_SyncStorage();
        [DllImport("__Internal")] private static extern void CM_CopyText(string text);
        [DllImport("__Internal")] private static extern string CM_Prompt(string title, string value);

        private static WebBridge _instance;
        private readonly Dictionary<int, WebSocketTransport> _sockets = new Dictionary<int, WebSocketTransport>();
        private WorkerTransport _engine;
        private int _nextId;

        private static WebBridge Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("WebBridge");
                    DontDestroyOnLoad(go);
                    _instance = go.AddComponent<WebBridge>();
                }
                return _instance;
            }
        }

        public void OnSocketOpened(string id) { WebSocketTransport s; if (_sockets.TryGetValue(int.Parse(id), out s)) s.RaiseOpened(); }
        public void OnSocketMessage(string data) { int n; var s = Split(data, out n); if (s != null) s.RaiseMessage(data.Substring(n)); }
        public void OnSocketClosed(string data) { int n; var s = Split(data, out n); if (s != null) s.RaiseClosed(data.Substring(n)); }
        public void OnEngineLine(string line) { if (_engine != null) foreach (string l in line.Split('\n')) _engine?.RaiseLine(l.Trim()); }
        public void OnEngineFailed(string message) { _engine?.RaiseFailed("Die Schach-Engine konnte im Browser nicht starten: " + message); }

        private WebSocketTransport Split(string data, out int offset)
        {
            offset = data.IndexOf('\n') + 1;
            WebSocketTransport s;
            return _sockets.TryGetValue(int.Parse(data.Substring(0, offset - 1)), out s) ? s : null;
        }

        public static void SyncStorage() { CM_SyncStorage(); }
        public static void Copy(string text) { CM_CopyText(text); }
        public static string Prompt(string title, string value) { return CM_Prompt(title, value); }

        public sealed class WebSocketTransport : ISocketTransport
        {
            private int _id = -1;
            public event Action Opened;
            public event Action<string> MessageReceived;
            public event Action<string> Closed;
            public void Connect(string url) { _id = Instance._nextId++; Instance._sockets[_id] = this; CM_SocketOpen(_id, url); }
            public void Send(string text) { CM_SocketSend(_id, text); }
            public void Dispose() { if (_id < 0) return; Instance._sockets.Remove(_id); CM_SocketClose(_id); _id = -1; }
            internal void RaiseOpened() { Opened?.Invoke(); }
            internal void RaiseMessage(string text) { MessageReceived?.Invoke(text); }
            internal void RaiseClosed(string reason) { Instance._sockets.Remove(_id); Closed?.Invoke(reason); }
        }

        /// <summary>Stockfish.js in einem Web Worker.</summary>
        public sealed class WorkerTransport : IUciTransport
        {
            public event Action<string> LineReceived;
            public event Action<string> Failed;
            public WorkerTransport(string url) { Instance._engine = this; CM_EngineStart(url); }
            public void Send(string line) { CM_EngineSend(line); }
            internal void RaiseLine(string line) { LineReceived?.Invoke(line); }
            internal void RaiseFailed(string message) { Failed?.Invoke(message); }
            public void Dispose() { if (Instance._engine == this) { Instance._engine = null; CM_EngineStop(); } }
        }
#endif
    }

    public static class Platform
    {
        public static bool IsWeb
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        public static ISocketTransport CreateSocket()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return new WebBridge.WebSocketTransport();
#else
            return new DotNetSocketTransport();
#endif
        }

        public static IUciTransport CreateEngine()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return new WebBridge.WorkerTransport(Application.streamingAssetsPath + "/Stockfish/stockfish.js");
#else
            return new ProcessTransport(EnginePath());
#endif
        }

        private static string EnginePath()
        {
            bool windows = Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor;
            string file = windows ? "stockfish.exe" : "stockfish";
            if (!Application.isEditor) return System.IO.Path.Combine(Application.streamingAssetsPath, "Stockfish", file);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../../../AI/Stockfish/bin", windows ? "windows" : "linux", file));
        }

        public static void Copy(string text)
        {
            GUIUtility.systemCopyBuffer = text;
#if UNITY_WEBGL && !UNITY_EDITOR
            WebBridge.Copy(text);
#endif
        }

        /// <summary>Im Browser ist Einfuegen in Unity-Textfelder nicht verlaesslich; dort oeffnet sich ein Browserdialog.</summary>
        public static string Paste(string title)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return WebBridge.Prompt(title, "");
#else
            return GUIUtility.systemCopyBuffer;
#endif
        }
    }
}
