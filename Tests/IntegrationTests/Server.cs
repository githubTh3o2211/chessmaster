using System.Buffers.Text;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ChessMaster.ChessCore;
using ChessMaster.Protocol;
using TestCommon;
using Xunit;

namespace IntegrationTests;

public sealed record Account(string Token, string Id, string Name);

/// <summary>Zugriff auf den laufenden Docker-Stack. Start ueber Tools/test-integration.ps1.</summary>
internal static class Server
{
    public static readonly string Url = (Environment.GetEnvironmentVariable("CHESS_SERVER") ?? "http://localhost:18080").TrimEnd('/');
    public static string Socket => "ws" + Url[4..] + ProtocolInfo.WebSocketPath;
    private static readonly HttpClient Http = new() { BaseAddress = new Uri(Url + "/api/"), Timeout = TimeSpan.FromSeconds(15) };
    private static int _n;

    public static string NewName() => "t" + DateTime.UtcNow.Ticks % 10_000_000_000 + "_" + Interlocked.Increment(ref _n);

    public static async Task<(HttpStatusCode Status, JsonElement Body)> Call(HttpMethod method, string path, string token = null, object body = null)
    {
        using var m = new HttpRequestMessage(method, path);
        if (token != null) m.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null) m.Content = JsonContent.Create(body);
        using var r = await Http.SendAsync(m);
        string text = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, r.Content.Headers.ContentType?.MediaType?.Contains("json") == true && text.Length > 0 ? JsonDocument.Parse(text).RootElement.Clone() : JsonSerializer.SerializeToElement(text));
    }

    private static async Task<Account> SignIn(string path, object body)
    {
        var (status, b) = await Call(HttpMethod.Post, path, null, body);
        Assert.Equal(HttpStatusCode.OK, status);
        var user = b.GetProperty("user");
        return new Account(b.GetProperty("token").GetString(), user.GetProperty("id").GetString(), user.GetProperty("username").GetString());
    }

    public static Task<Account> Guest(string name = "Gast") => SignIn("auth/guest", new { name });
    public static Task<Account> Register(string name = null) => SignIn("auth/register", new { username = name ?? NewName(), password = "geheim-1234" });

    public static async Task<string> AdminToken() => (await SignIn("auth/login", new
        { username = Environment.GetEnvironmentVariable("ADMIN_USERNAME") ?? "admin", password = Environment.GetEnvironmentVariable("ADMIN_PASSWORD") })).Token;

    /// <summary>Dasselbe Token, wie es Versionen vor dem Zuruecksetzen von Passwoertern ausgestellt haben: ohne "ver".</summary>
    public static string WithoutVersion(string token)
    {
        var parts = token.Split('.');
        var claims = JsonNode.Parse(Base64Url.DecodeFromChars(parts[1]))!.AsObject();
        Assert.True(claims.Remove("ver"));
        string text = parts[0] + "." + Base64Url.EncodeToString(Encoding.UTF8.GetBytes(claims.ToJsonString()));
        string secret = Environment.GetEnvironmentVariable("JWT_SECRET") ?? "nur-fuer-tests-nur-fuer-tests-nur-fuer-tests";
        return text + "." + Base64Url.EncodeToString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(text)));
    }

    public static async Task<TestPlayer> Connect(Account a)
    {
        var p = new TestPlayer();
        await p.Online(Socket, a.Token, "");
        Assert.Equal(a.Id, p.Connection.Me.Id);
        return p;
    }

    /// <summary>Paart zwei Konten ueber das oeffentliche Matchmaking; jede Testmethode nutzt eine eigene Bedenkzeit.</summary>
    public static async Task<(TestPlayer a, TestPlayer b)> Match(Account x, Account y, TimeControl tc, bool rated = false)
    {
        var a = await Connect(x); var b = await Connect(y);
        foreach (var p in new[] { a, b }) p.Connection.Send(new QueueJoin { TimeControl = tc, Rated = rated });
        await TestPlayer.Until(() => a.Game != null && b.Game != null, "Paarung", 10000, a, b);
        Assert.Equal(a.Game.Id, b.Game.Id);
        return (a, b);
    }

    public static async Task<T> Eventually<T>(Func<Task<T>> read, Func<T, bool> ok, string what)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            var v = await read();
            if (ok(v)) return v;
            Assert.True(sw.ElapsedMilliseconds < 8000, "Zeitlimit: " + what + " " + v);
            await Task.Delay(100);
        }
    }
}
