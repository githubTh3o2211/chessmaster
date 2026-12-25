using System.Diagnostics;
using ChessMaster.ChessAI;
using ChessMaster.ChessCore;
using Xunit;
using Xunit.Abstractions;

namespace EngineTests;

/// <summary>Tests gegen die echte Stockfish-Binaerdatei der jeweiligen Plattform.</summary>
public abstract class EngineTestBase : IDisposable
{
    protected readonly UciEngine Engine;
    protected readonly ITestOutputHelper Out;

    protected EngineTestBase(ITestOutputHelper output)
    {
        Out = output;
        Engine = new UciEngine(new ProcessTransport(Locate()));
    }

    public static string Locate()
    {
        var fromEnv = Environment.GetEnvironmentVariable("STOCKFISH_PATH");
        if (!string.IsNullOrEmpty(fromEnv)) return fromEnv;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "AI", "Stockfish"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "AI", "Stockfish", "bin", OperatingSystem.IsWindows() ? "windows/stockfish.exe" : "linux/stockfish");
    }

    public void Dispose() => Engine.Dispose();
}

public class DifficultyTests(ITestOutputHelper o) : EngineTestBase(o)
{
    public static TheoryData<string> Ids() { var d = new TheoryData<string>(); foreach (var x in Difficulty.All) d.Add(x.Id); return d; }

    [Fact] public void Seven_levels() => Assert.Equal(7, Difficulty.All.Count);

    [Theory]
    [MemberData(nameof(Ids))]
    public async Task Level_plays_legal_moves_in_time(string id)
    {
        var d = Difficulty.ById(id);
        var rng = new Random(1);
        await Engine.Ready;
        Assert.Contains("Stockfish", Engine.Name);
        var game = new ChessGame();
        var worst = 0L;
        for (int i = 0; i < 8; i++)
        {
            var sw = Stopwatch.StartNew();
            var result = await Engine.SearchAsync(game.StartFen, game.UciMoves(), d.Settings);
            worst = Math.Max(worst, sw.ElapsedMilliseconds);
            Assert.True(game.TryMove(MoveSelector.Choose(result, d.Settings, rng), out _));
        }
        Out.WriteLine($"{d.Name}: langsamster Zug {worst} ms, {string.Join(' ', game.History.Select(h => h.San))}");
        Assert.True(worst < d.Settings.MoveTimeMs + 1500, $"{worst} ms");
    }
}

public class StrengthTests(ITestOutputHelper o) : EngineTestBase(o)
{
    /// <summary>Benachbarte Stufengruppen muessen sich in echten Partien deutlich unterscheiden.</summary>
    [Theory]
    [InlineData("easy", "beginner")]
    [InlineData("normal", "easy")]
    [InlineData("advanced", "normal")]
    [InlineData("hard", "advanced")]
    public async Task Higher_level_wins(string strongId, string weakId)
    {
        const int games = 6;
        double score = 0;
        for (int g = 0; g < games; g++) score += await Play(Engine, strongId, weakId, g);
        Out.WriteLine($"{strongId} - {weakId}: {score}/{games}");
        Assert.True(score > games / 2.0, $"{strongId} holte nur {score}/{games}");
    }

    /// <summary>Die oberen Stufen rechnen sekundenlang je Zug. Acht Partien, vier gleichzeitig, jede mit eigener Engine.</summary>
    [Theory]
    [Trait("Category", "Long")]
    [InlineData("expert", "hard")]
    [InlineData("master", "expert")]
    public async Task Higher_level_wins_at_the_top(string strongId, string weakId)
    {
        const int games = 8;
        var scores = new double[games];
        await Parallel.ForAsync(0, games, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (g, _) =>
        {
            using var engine = new UciEngine(new ProcessTransport(Locate()));
            scores[g] = await Play(engine, strongId, weakId, g);
        });
        Out.WriteLine($"{strongId} - {weakId}: {scores.Sum()}/{games} ({string.Join(' ', scores)})");
        Assert.True(scores.Sum() > games / 2.0, $"{strongId} holte nur {scores.Sum()}/{games}");
    }

    /// <summary>Punkte der staerkeren Stufe. Nach 160 Halbzuegen entscheidet eine tiefe Bewertung.</summary>
    private static async Task<double> Play(UciEngine engine, string strongId, string weakId, int g)
    {
        var strong = Difficulty.ById(strongId).Settings; var weak = Difficulty.ById(weakId).Settings;
        var rng = new Random(g);
        var game = new ChessGame();
        engine.NewGame();
        while (!game.IsOver && game.Ply < 160)
        {
            bool strongTurn = (game.SideToMove == Side.White) == (g % 2 == 0);
            var s = strongTurn ? strong : weak;
            Assert.True(game.TryMove(MoveSelector.Choose(await engine.SearchAsync(game.StartFen, game.UciMoves(), s), s, rng), out _));
        }
        if (game.Status == GameStatus.Checkmate) return (game.Result == "1-0") == (g % 2 == 0) ? 1 : 0;
        if (game.IsOver) return 0.5;
        var e = (await engine.SearchAsync(game.StartFen, game.UciMoves(), new EngineSettings { Depth = 12 })).Best.Value * (game.SideToMove == Side.White ? 1 : -1) * (g % 2 == 0 ? 1 : -1);
        return e > 200 ? 1 : e < -200 ? 0 : 0.5;
    }
}

public class AnalysisTests(ITestOutputHelper o) : EngineTestBase(o)
{
    private static readonly EngineSettings Fast = new() { Depth = 12, MoveTimeMs = 1000 };

    private async Task<GameAnalysis> Analyze(string sans, string fen = null)
    {
        var game = new ChessGame(fen);
        foreach (var s in sans.Split(' ')) Assert.True(game.TryMoveSan(s, out _), s);
        var a = await GameAnalyzer.AnalyzeAsync(Engine, game, Fast);
        foreach (var m in a.Moves) Out.WriteLine($"{m.Move.San} {m.EvalWhite} {m.Quality} {m.Explanation}");
        return a;
    }

    [Fact]
    public async Task Finds_allowed_mate()
    {
        var a = await Analyze("f3 e5 g4 Qh4#");
        Assert.Equal(MoveQuality.Blunder, a.Moves[2].Quality);
        Assert.Contains("Matt im nächsten Zug", a.Moves[2].Explanation);
        Assert.Equal(MoveQuality.Best, a.Moves[3].Quality);
        Assert.Equal(-10000, a.Moves[3].EvalWhite);
        Assert.True(a.BlackAccuracy > a.WhiteAccuracy);
    }

    [Fact]
    public async Task Explains_hanging_queen()
    {
        var a = await Analyze("e4 e5 Qh5 Nc6 Qxe5+ Nxe5");
        Assert.Equal(MoveQuality.Blunder, a.Moves[4].Quality);
        Assert.Contains("Die Dame steht auf e5 ungedeckt", a.Moves[4].Explanation);
    }

    [Fact]
    public async Task Explains_fork()
    {
        var a = await Analyze("Qd6 Nf5+", "8/6kp/8/2q3p1/3N4/7P/5PP1/6K1 b - - 0 1");
        Assert.Contains("Gabel", a.Moves[0].Explanation);
        Assert.Contains("den König und die Dame", a.Moves[0].Explanation);
    }

    [Fact]
    public async Task Cancel_ends_running_search_and_engine_stays_usable()
    {
        await Engine.Ready;
        var slow = Engine.SearchAsync(null, null, new EngineSettings { MoveTimeMs = 60000 });
        await Task.Delay(100);
        Engine.CancelAll();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slow);
        Assert.NotNull((await Engine.SearchAsync(null, null, Fast)).BestMove);
    }

    [Fact]
    public async Task Mated_position_has_no_move() =>
        Assert.Null((await Engine.SearchAsync(null, ["f2f3", "e7e5", "g2g4", "d8h4"], Fast)).BestMove);

    [Fact] public void Missing_binary_is_reported() => Assert.Throws<EngineException>(() => new ProcessTransport("gibt/es/nicht"));
}

public class SelectorTests
{
    private static SearchResult Result(params int[] values) => new()
    {
        BestMove = "m0",
        Lines = values.Select((v, i) => new EngineLine { Rank = i + 1, ScoreCp = v, Pv = ["m" + i] }).ToList()
    };

    [Fact]
    public void Varies_only_between_equal_moves()
    {
        var s = new EngineSettings { VariationCp = 10 };
        var picks = Enumerable.Range(0, 200).Select(i => MoveSelector.Choose(Result(50, 45, 41, 10), s, new Random(i))).ToHashSet();
        Assert.Equal(["m0", "m1", "m2"], picks.Order());
    }

    [Fact]
    public void Blunders_stay_within_limit()
    {
        var s = new EngineSettings { VariationCp = 10, BlunderChance = 1, BlunderMaxCp = 200 };
        for (int i = 0; i < 100; i++) Assert.Equal("m1", MoveSelector.Choose(Result(50, -100, -400), s, new Random(i)));
    }

    [Theory]
    [InlineData(0, -400, false, MoveQuality.Blunder)] [InlineData(900, 700, false, MoveQuality.Good)] [InlineData(0, -400, true, MoveQuality.Best)] [InlineData(30, -40, false, MoveQuality.Inaccuracy)]
    public void Classification(int before, int after, bool best, MoveQuality q) => Assert.Equal(q, GameAnalyzer.Classify(before, after, best));
}
