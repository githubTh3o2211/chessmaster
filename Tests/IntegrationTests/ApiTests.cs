using System.Net;
using System.Net.WebSockets;
using ChessMaster.ChessCore;
using ChessMaster.Protocol;
using TestCommon;
using Xunit;
using static IntegrationTests.Server;

namespace IntegrationTests;

public class ApiTests
{
    [Fact]
    public async Task Registration_validates_and_names_are_unique_ignoring_case()
    {
        string name = NewName();
        await Register(name);
        Assert.Equal(HttpStatusCode.Conflict, (await Call(HttpMethod.Post, "auth/register", null, new { username = name.ToUpperInvariant(), password = "geheim-1234" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Call(HttpMethod.Post, "auth/register", null, new { username = "ab", password = "geheim-1234" })).Status);
        var (status, body) = await Call(HttpMethod.Post, "auth/register", null, new { username = NewName(), password = "kurz" });
        Assert.Equal((HttpStatusCode.BadRequest, true), (status, body.GetProperty("detail").GetString()!.Contains("Passwort")));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Call(HttpMethod.Post, "auth/login", null, new { username = name, password = "falsch-1234" })).Status);
        var (ok, session) = await Call(HttpMethod.Post, "auth/login", null, new { username = name, password = "geheim-1234" });
        Assert.Equal(HttpStatusCode.OK, ok);
        Assert.Equal(HttpStatusCode.OK, (await Call(HttpMethod.Post, "auth/refresh", session.GetProperty("token").GetString())).Status);
    }

    [Fact]
    public async Task Guests_have_no_account_features()
    {
        var g = await Guest("  Zu<b>Gast</b> ");
        Assert.Equal("ZubGastb", g.Name);
        Assert.Equal(HttpStatusCode.OK, (await Call(HttpMethod.Get, "me", g.Token)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Call(HttpMethod.Get, "friends", g.Token)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Call(HttpMethod.Patch, "me", g.Token, new { avatar = "w_king" })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Call(HttpMethod.Get, "me")).Status);
        using var p = await Connect(g);
        p.Connection.Send(new QueueJoin { TimeControl = new TimeControl(300, 0), Rated = true });
        await TestPlayer.Until(() => p.Last<ErrorMessage>() != null, "Ablehnung", 5000, p);
        Assert.Equal(ErrorCodes.RatedNeedsAccount, p.Last<ErrorMessage>().Code);
    }

    [Fact]
    public async Task Avatar_and_account_deletion()
    {
        var a = await Register();
        Assert.Equal(HttpStatusCode.BadRequest, (await Call(HttpMethod.Patch, "me", a.Token, new { avatar = "../x" })).Status);
        Assert.Equal("b_queen", (await Call(HttpMethod.Patch, "me", a.Token, new { avatar = "b_queen" })).Body.GetProperty("avatar").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await Call(HttpMethod.Delete, "me", a.Token)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Call(HttpMethod.Get, "me", a.Token)).Status);
    }

    [Fact]
    public async Task Admin_can_ban_and_ban_disconnects_immediately()
    {
        var user = await Register();
        Assert.Equal(HttpStatusCode.Forbidden, (await Call(HttpMethod.Get, "admin/overview", user.Token)).Status);
        var (_, s) = await Call(HttpMethod.Post, "auth/login", null, new { username = Environment.GetEnvironmentVariable("ADMIN_USERNAME") ?? "admin", password = Environment.GetEnvironmentVariable("ADMIN_PASSWORD") });
        string admin = s.GetProperty("token").GetString();
        using var p = await Connect(user);
        await Eventually(() => Call(HttpMethod.Get, "admin/overview", admin), r => r.Body.GetProperty("hub").ValueKind == System.Text.Json.JsonValueKind.Object && r.Body.GetProperty("hub").GetProperty("online").GetInt32() > 0, "Kennzahlen");
        Assert.Equal(user.Id, Assert.Single((await Call(HttpMethod.Get, "admin/users?q=" + user.Name, admin)).Body.EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await Call(HttpMethod.Post, "admin/users/" + user.Id + "/ban", admin)).Status);
        await TestPlayer.Until(() => p.EndedWith != null, "Trennung", 5000, p);
        Assert.Equal(HttpStatusCode.Forbidden, (await Call(HttpMethod.Post, "auth/login", null, new { username = user.Name, password = "geheim-1234" })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Call(HttpMethod.Post, "auth/refresh", user.Token)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await Call(HttpMethod.Post, "admin/users/" + user.Id + "/unban", admin)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Call(HttpMethod.Post, "auth/refresh", user.Token)).Status);
    }

    [Fact]
    public async Task Tls_endpoint_serves_api_and_websocket()
    {
        string https = Environment.GetEnvironmentVariable("CHESS_SERVER_TLS") ?? "https://localhost:18443";
        using var http = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true });
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(https + "/api/leaderboard/blitz")).StatusCode);
        using var s = new ClientWebSocket();
        s.Options.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        await s.ConnectAsync(new Uri("wss" + https[5..] + "/ws"), default);
        await s.SendAsync(System.Text.Encoding.UTF8.GetBytes(MessageCodec.Encode(new Hello { Token = (await Guest()).Token })), WebSocketMessageType.Text, true, default);
        var buffer = new byte[4096];
        var r = await s.ReceiveAsync(buffer, new CancellationTokenSource(5000).Token);
        Assert.True(MessageCodec.TryDecode(System.Text.Encoding.UTF8.GetString(buffer, 0, r.Count), out var m) && m is Welcome);
    }
}

/// <summary>Laufen einzeln nach den uebrigen Tests, weil sie Dienste neu starten oder Grenzen ausschoepfen.</summary>
[Trait("Category", "Disruptive")]
public class DisruptiveTests
{
    private static async Task Compose(string arguments)
    {
        var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("docker", "compose -p " + (Environment.GetEnvironmentVariable("COMPOSE_PROJECT_NAME") ?? "chessmaster-test") + " " + arguments)
            { WorkingDirectory = Environment.GetEnvironmentVariable("CHESS_ROOT") })!;
        await p.WaitForExitAsync();
        Assert.Equal(0, p.ExitCode);
    }

    [Fact]
    public async Task Running_game_survives_restart_of_the_multiplayer_service()
    {
        var (a, b) = await Match(await Guest("Anna"), await Guest("Bert"), new TimeControl(600, 0));
        using (a) using (b)
        {
            await TestPlayer.Play(a, b, "e2e4", "e7e5", "g1f3");
            string id = a.Game.Id;
            // Schwarz denkt sechs Sekunden nach; der Neustart darf diese Zeit nicht zurueckgeben.
            var thought = DateTime.UtcNow.AddSeconds(6);
            await TestPlayer.Until(() => DateTime.UtcNow > thought, "Bedenkzeit", 8000, a, b);
            long before = a.Game.RemainingMs(Side.Black);
            var restart = Compose("restart multiplayer");
            await TestPlayer.Until(() => a.Connection.State != ChessMaster.GameClient.ConnectionState.Online, "Neustart bemerkt", 30000, a, b);
            await TestPlayer.Until(() => a.Connection.State == ChessMaster.GameClient.ConnectionState.Online && b.Connection.State == ChessMaster.GameClient.ConnectionState.Online, "wieder online", 40000, a, b);
            await restart;
            Assert.Equal((id, id, 3), (a.Game.Id, b.Game.Id, a.Game.Game.Ply));
            Assert.InRange(a.Game.RemainingMs(Side.Black), before - 40000, before + 500);
            await TestPlayer.Play(a, b, "b8c6", "f1b5");
        }
    }

    [Fact]
    public async Task Too_many_logins_are_throttled()
    {
        var results = new List<HttpStatusCode>();
        for (int i = 0; i < 40; i++) results.AddRange(await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ => (await Call(HttpMethod.Post, "auth/login", null, new { username = "ab", password = "x" })).Status)));
        Assert.Contains(HttpStatusCode.TooManyRequests, results);
        Assert.DoesNotContain(HttpStatusCode.OK, results);
    }
}
