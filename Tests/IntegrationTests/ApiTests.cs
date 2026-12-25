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
        var user = await Register(); var friend = await Register();
        Assert.Equal(HttpStatusCode.Forbidden, (await Call(HttpMethod.Get, "admin/overview", user.Token)).Status);
        string admin = await AdminToken();
        using var p = await Connect(user);
        await Eventually(() => Call(HttpMethod.Get, "admin/overview", admin), r => r.Body.GetProperty("hub").ValueKind == System.Text.Json.JsonValueKind.Object && r.Body.GetProperty("hub").GetProperty("online").GetInt32() > 0, "Kennzahlen");
        Assert.Equal(user.Id, Assert.Single((await Call(HttpMethod.Get, "admin/users?q=" + user.Name, admin)).Body.EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await Call(HttpMethod.Post, "admin/users/" + user.Id + "/ban", admin)).Status);
        await TestPlayer.Until(() => p.EndedWith != null, "Trennung", 5000, p);
        Assert.Equal(HttpStatusCode.Forbidden, (await Call(HttpMethod.Post, "auth/login", null, new { username = user.Name, password = "geheim-1234" })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Call(HttpMethod.Post, "auth/refresh", user.Token)).Status);
        // Auch ein noch gueltiges Token oeffnet nichts mehr; Namen und Loeschen eingeschlossen.
        foreach (string path in new[] { "me", "me/games", "friends", "users/" + friend.Name }) Assert.Equal(HttpStatusCode.Unauthorized, (await Call(HttpMethod.Get, path, user.Token)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Call(HttpMethod.Post, "friends", user.Token, new { username = friend.Name })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Call(HttpMethod.Patch, "me", user.Token, new { avatar = "w_king" })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Call(HttpMethod.Delete, "me", user.Token)).Status);
        Assert.Empty((await Call(HttpMethod.Get, "friends", friend.Token)).Body.EnumerateArray());
        Assert.Equal(HttpStatusCode.NoContent, (await Call(HttpMethod.Post, "admin/users/" + user.Id + "/unban", admin)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Call(HttpMethod.Get, "friends", user.Token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Call(HttpMethod.Post, "auth/refresh", user.Token)).Status);
    }

    [Fact]
    public async Task Password_reset_ends_all_sessions_of_the_account()
    {
        var user = await Register(); var other = await Register(); var guest = await Guest();
        string admin = await AdminToken(), reset = "admin/users/" + user.Id + "/reset-password", legacy = WithoutVersion(user.Token);
        Assert.Equal(HttpStatusCode.OK, (await Call(HttpMethod.Get, "friends", legacy)).Status);
        using var p = await Connect(user); using var q = await Connect(other); using var g = await Connect(guest);

        var (status, body) = await Call(HttpMethod.Post, reset, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        string password = body.GetProperty("password").GetString();
        Assert.Matches("^[a-hjkmnp-z2-9]{5}(-[a-hjkmnp-z2-9]{5}){2}$", password);
        await TestPlayer.Until(() => p.EndedWith != null, "Trennung", 5000, p, q, g);
        Assert.Equal(ErrorCodes.Unauthorized, p.EndedWith);

        foreach (string token in new[] { user.Token, legacy })
        {
            foreach (string path in new[] { "me", "friends", "me/games" }) Assert.Equal(HttpStatusCode.Unauthorized, (await Call(HttpMethod.Get, path, token)).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Call(HttpMethod.Post, "auth/refresh", token)).Status);
            using var again = new TestPlayer();
            again.Connection.Connect(Socket, () => token, "");
            await TestPlayer.Until(() => again.EndedWith != null, "Ablehnung", 5000, again, q, g);
            Assert.Equal(ErrorCodes.Unauthorized, again.EndedWith);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await Call(HttpMethod.Post, "auth/login", null, new { username = user.Name, password = "geheim-1234" })).Status);
        var (ok, session) = await Call(HttpMethod.Post, "auth/login", null, new { username = user.Name, password });
        Assert.Equal(HttpStatusCode.OK, ok);
        string fresh = session.GetProperty("token").GetString();
        Assert.Equal(HttpStatusCode.OK, (await Call(HttpMethod.Get, "friends", fresh)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Call(HttpMethod.Post, "auth/refresh", fresh)).Status);
        using (await Connect(user with { Token = fresh })) { }

        // Andere Konten und Gaeste merken nichts davon.
        q.Pump(); g.Pump();
        Assert.Equal((null, null), (q.EndedWith, g.EndedWith));
        foreach (var a in new[] { other, guest }) Assert.Equal(HttpStatusCode.OK, (await Call(HttpMethod.Post, "auth/refresh", a.Token)).Status);
    }

    [Fact]
    public async Task Password_reset_is_for_admins_and_never_for_admin_accounts()
    {
        var user = await Register(); var victim = await Register();
        string admin = await AdminToken();
        foreach (var (token, expected) in new[] { (null, HttpStatusCode.Unauthorized), ((await Guest()).Token, HttpStatusCode.Forbidden), (user.Token, HttpStatusCode.Forbidden) })
            Assert.Equal(expected, (await Call(HttpMethod.Post, "admin/users/" + victim.Id + "/reset-password", token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Call(HttpMethod.Get, "me", victim.Token)).Status);

        string adminId = (await Call(HttpMethod.Get, "me", admin)).Body.GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NotFound, (await Call(HttpMethod.Post, "admin/users/" + adminId + "/reset-password", admin)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Call(HttpMethod.Post, "admin/users/" + Guid.NewGuid().ToString("N") + "/reset-password", admin)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Call(HttpMethod.Get, "admin/overview", admin)).Status);
        await AdminToken();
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
    private static readonly string Project = Environment.GetEnvironmentVariable("COMPOSE_PROJECT_NAME") ?? "chessmaster-test";

    private static async Task<(int Code, string Output)> Docker(string arguments)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("docker", arguments)
            { WorkingDirectory = Environment.GetEnvironmentVariable("CHESS_ROOT"), RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8 })!;
        var output = p.StandardOutput.ReadToEndAsync(); var error = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        return (p.ExitCode, await output + await error);
    }

    private static async Task<string> Compose(string arguments)
    {
        var (code, output) = await Docker("compose -p " + Project + " " + arguments);
        Assert.True(code == 0, output);
        return output;
    }

    [Fact]
    public async Task Multiplayer_waits_for_the_database_instead_of_crashing()
    {
        string container = Project + "-multiplayer-1";
        async Task<string> Inspect(string format) => (await Docker("inspect " + container + " --format \"" + format + "\"")).Output.Trim();
        await Compose("pause postgres"); // statt stop: Die Testdatenbank liegt im Arbeitsspeicher
        string started;
        try
        {
            await Compose("restart multiplayer");
            started = await Inspect("{{.State.StartedAt}}");
            var limit = DateTime.UtcNow.AddSeconds(60);
            while (!(await Docker("logs --since " + started + " " + container)).Output.Contains("Warte auf Datenbank")) { Assert.True(DateTime.UtcNow < limit, "kein Hinweis im Protokoll"); await Task.Delay(500); }
            Assert.Equal("running", await Inspect("{{.State.Status}}"));
        }
        finally { await Compose("unpause postgres"); }
        var healthy = DateTime.UtcNow.AddSeconds(60);
        while (await Inspect("{{.State.Health.Status}}") != "healthy") { Assert.True(DateTime.UtcNow < healthy, "wird nicht bereit"); await Task.Delay(500); }
        Assert.Equal(started + " 0", await Inspect("{{.State.StartedAt}} {{.RestartCount}}"));
    }

    [Theory]
    [InlineData("Admin__Password=kurz", "Admin-Konto: Das Passwort braucht 8 bis 128 Zeichen.")]
    [InlineData("Jwt__Secret=zu-kurz", "Jwt:Secret muss mindestens 32 Zeichen lang sein.")]
    [InlineData("ConnectionStrings__Postgres=Host=postgres;Database=chessmaster;Username=chessmaster;Password=falsch;GSS Encryption Mode=Disable", "Datenbank: 28P01: password authentication failed")]
    public async Task Wrong_settings_end_migrate_with_a_clear_message(string setting, string expected)
    {
        var (code, output) = await Docker("compose -p " + Project + " run --rm --no-deps -e \"" + setting + "\" migrate");
        Assert.True(code == 1, code + ": " + output);
        Assert.Contains("Abbruch: " + expected, output);
        Assert.DoesNotContain("   at ", output);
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
