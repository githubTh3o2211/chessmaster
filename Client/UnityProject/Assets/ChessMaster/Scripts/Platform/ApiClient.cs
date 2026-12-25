using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using ChessMaster.Client.Data;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;

namespace ChessMaster.Client
{
    /// <summary>REST-Zugriff auf das Backend. Rueckrufe laufen im Haupt-Thread; Fehlertexte sind fuer die Anzeige bestimmt.</summary>
    public sealed class ApiClient
    {
        private readonly MonoBehaviour _runner;
        private readonly Settings _settings;

        public ApiClient(MonoBehaviour runner, Settings settings) { _runner = runner; _settings = settings; }

        public ApiUser User { get; private set; }
        public bool SignedIn { get { return User != null; } }
        public string Token { get { return _settings.Token; } }

        public string BaseUrl
        {
            get
            {
                // Im Browser gehoert das Backend zur selben Herkunft wie die Seite.
                if (Platform.IsWeb && !string.IsNullOrEmpty(Application.absoluteURL)) return new Uri(Application.absoluteURL).GetLeftPart(UriPartial.Authority);
                return _settings.ServerUrl.TrimEnd('/');
            }
        }

        public string SocketUrl
        {
            get
            {
                string b = BaseUrl;
                return (b.StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "wss" + b.Substring(5) : "ws" + b.Substring(4)) + ChessMaster.Protocol.ProtocolInfo.WebSocketPath;
            }
        }

        public void Guest(string name, Action done, Action<string> fail) { SignIn("auth/guest", Body("name", name), done, fail); }
        public void Login(string username, string password, Action done, Action<string> fail) { SignIn("auth/login", Body("username", username, "password", password), done, fail); }
        public void Register(string username, string password, Action done, Action<string> fail) { SignIn("auth/register", Body("username", username, "password", password), done, fail); }

        private void SignIn(string path, object body, Action done, Action<string> fail)
        {
            Request<ApiSession>("POST", path, body, s => { _settings.Token = s.Token; User = s.User; App.Instance.SaveSettings(); done(); }, fail);
        }

        /// <summary>Meldet mit gespeichertem Token an und erneuert es dabei.</summary>
        public void Resume(Action done, Action<string> fail)
        {
            if (string.IsNullOrEmpty(_settings.Token)) { fail(null); return; }
            Request<ApiSession>("POST", "auth/refresh", Body(), s => { _settings.Token = s.Token; User = s.User; App.Instance.SaveSettings(); done(); },
                e => fail(string.IsNullOrEmpty(_settings.Token) ? null : e));
        }

        public void SignOut() { User = null; _settings.Token = null; App.Instance.SaveSettings(); }

        public void Me(Action<ApiUser> done, Action<string> fail) { Request<ApiUser>("GET", "me", null, u => { User = u; done(u); }, fail); }
        public void SetAvatar(string avatar, Action done, Action<string> fail) { Request<ApiUser>("PATCH", "me", Body("avatar", avatar), u => { User = u; done(); }, fail); }
        public void MyGames(int page, Action<List<ApiGame>> done, Action<string> fail) { Request("GET", "me/games?page=" + page, null, done, fail); }
        public void Game(string id, Action<ApiGame> done, Action<string> fail) { Request("GET", "games/" + id, null, done, fail); }
        public void Leaderboard(string category, Action<List<ApiLeader>> done, Action<string> fail) { Request("GET", "leaderboard/" + category, null, done, fail); }
        public void Friends(Action<List<ApiFriend>> done, Action<string> fail) { Request("GET", "friends", null, done, fail); }
        public void AddFriend(string username, Action done, Action<string> fail) { Request<object>("POST", "friends", Body("username", username), _ => done(), fail); }
        public void AcceptFriend(string id, Action done, Action<string> fail) { Request<object>("POST", "friends/" + id + "/accept", Body(), _ => done(), fail); }
        public void RemoveFriend(string id, Action done, Action<string> fail) { Request<object>("DELETE", "friends/" + id, null, _ => done(), fail); }

        private static Dictionary<string, string> Body(params string[] pairs)
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i + 1 < pairs.Length; i += 2) d[pairs[i]] = pairs[i + 1];
            return d;
        }

        private void Request<T>(string method, string path, object body, Action<T> done, Action<string> fail) where T : class
        {
            _runner.StartCoroutine(Run(method, path, body, done, fail));
        }

        private IEnumerator Run<T>(string method, string path, object body, Action<T> done, Action<string> fail) where T : class
        {
            using (var r = new UnityWebRequest(BaseUrl + "/api/" + path, method))
            {
                r.downloadHandler = new DownloadHandlerBuffer();
                r.timeout = 12;
                if (body != null)
                {
                    r.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(body)));
                    r.SetRequestHeader("Content-Type", "application/json");
                }
                if (!string.IsNullOrEmpty(_settings.Token) && !path.StartsWith("auth/login") && !path.StartsWith("auth/register") && !path.StartsWith("auth/guest"))
                    r.SetRequestHeader("Authorization", "Bearer " + _settings.Token);
                yield return r.SendWebRequest();

                if (r.result == UnityWebRequest.Result.Success)
                {
                    T value = null;
                    string parse = null;
                    try { if (r.downloadHandler.data != null && r.downloadHandler.data.Length > 0) value = JsonConvert.DeserializeObject<T>(r.downloadHandler.text); }
                    catch (JsonException) { parse = "Unter dieser Adresse antwortet kein ChessMaster-Server."; }
                    if (parse != null) fail(parse); else done(value);
                    yield break;
                }
                if (r.result == UnityWebRequest.Result.ConnectionError) { fail("Der Server ist nicht erreichbar. Läuft er, und stimmt die Adresse in den Einstellungen?"); yield break; }
                if (r.responseCode == 401 && !path.StartsWith("auth/login")) { SignOut(); fail("Deine Anmeldung ist abgelaufen. Bitte melde dich neu an."); yield break; }
                if (r.responseCode == 429) { fail("Zu viele Anfragen. Bitte warte einen Moment."); yield break; }
                ApiProblem p = null;
                try { p = JsonConvert.DeserializeObject<ApiProblem>(r.downloadHandler.text); } catch (JsonException) { }
                fail(p != null && !string.IsNullOrEmpty(p.Detail) ? p.Detail : "Der Server meldet einen Fehler (" + r.responseCode + ").");
            }
        }
    }
}
