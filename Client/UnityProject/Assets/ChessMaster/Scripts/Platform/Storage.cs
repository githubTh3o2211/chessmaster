using System;
using System.Collections.Generic;
using System.IO;
using ChessMaster.Client.Data;
using Newtonsoft.Json;
using UnityEngine;

namespace ChessMaster.Client
{
    /// <summary>
    /// Lokale Daten. Desktop: Ordner "UserData" neben dem Programm (nichts auf C:), sofern beschreibbar.
    /// Browser: IndexedDB ueber persistentDataPath.
    /// </summary>
    public static class Storage
    {
        private static string _root;

        public static string Root { get { return _root ?? (_root = FindRoot()); } }

        private static string FindRoot()
        {
            if (Platform.IsWeb) return Application.persistentDataPath;
            foreach (string arg in Environment.GetCommandLineArgs())
                if (arg.StartsWith("--userdata=", StringComparison.Ordinal)) { Directory.CreateDirectory(arg.Substring(11)); return Path.GetFullPath(arg.Substring(11)); }
            string portable = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserData"));
            try
            {
                Directory.CreateDirectory(portable);
                string probe = Path.Combine(portable, ".write");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return portable;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return Application.persistentDataPath; }
        }

        public static T Load<T>(string file) where T : class
        {
            string path = Path.Combine(Root, file);
            try { return File.Exists(path) ? JsonConvert.DeserializeObject<T>(File.ReadAllText(path)) : null; }
            catch (Exception e) when (e is IOException || e is JsonException || e is UnauthorizedAccessException) { Debug.LogWarning("Datei nicht lesbar: " + path + " " + e.Message); return null; }
        }

        public static void Save(string file, object data)
        {
            string path = Path.Combine(Root, file);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                // Erst vollstaendig schreiben, dann ersetzen: Ein Absturz hinterlaesst keine halbe Datei.
                string temp = path + ".tmp";
                File.WriteAllText(temp, JsonConvert.SerializeObject(data));
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
                Sync();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Debug.LogWarning("Speichern fehlgeschlagen: " + e.Message); }
        }

        public static void Delete(string file)
        {
            try { File.Delete(Path.Combine(Root, file)); Sync(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Debug.LogWarning(e.Message); }
        }

        private static void Sync()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            WebBridge.SyncStorage();
#endif
        }

        // ---------- Partien ----------

        private const int MaxGames = 300;
        private static List<GameRecord> _games;

        /// <summary>Alle lokalen Partien, neueste zuerst.</summary>
        public static List<GameRecord> Games
        {
            get
            {
                if (_games != null) return _games;
                _games = new List<GameRecord>();
                string dir = Path.Combine(Root, "games");
                if (Directory.Exists(dir))
                    foreach (string f in Directory.GetFiles(dir, "*.json"))
                    {
                        var g = Load<GameRecord>(Path.Combine("games", Path.GetFileName(f)));
                        if (g != null && g.Id != null && g.Moves != null) _games.Add(g);
                    }
                _games.Sort((a, b) => b.UpdatedAt.CompareTo(a.UpdatedAt));
                return _games;
            }
        }

        public static void SaveGame(GameRecord g)
        {
            g.UpdatedAt = DateTime.UtcNow;
            Games.Remove(g);
            Games.RemoveAll(x => x.Id == g.Id);
            Games.Insert(0, g);
            Save(Path.Combine("games", g.Id + ".json"), g);
            while (Games.Count > MaxGames) DeleteGame(Games[Games.Count - 1]);
        }

        public static void DeleteGame(GameRecord g) { Games.Remove(g); Delete(Path.Combine("games", g.Id + ".json")); }
    }
}
