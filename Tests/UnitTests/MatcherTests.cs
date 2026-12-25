using ChessMaster.Data;
using ChessMaster.Matchmaking;
using Xunit;

namespace UnitTests;

public class MatcherTests
{
    private static QueueEntry E(string id, int rating, long since = 0, int b = 300, bool rated = true) => new(id, rating, b, 0, rated, since);

    [Fact]
    public void Pairs_only_same_time_control_and_mode()
    {
        Assert.Empty(Matcher.Pair([E("a", 1200), E("b", 1200, b: 60), E("c", 1200, rated: false)], 1000));
    }

    [Fact]
    public void Picks_closest_rating()
    {
        var pair = Assert.Single(Matcher.Pair([E("a", 1200), E("b", 1290, 1), E("c", 1210, 2)], 1000));
        Assert.Equal(("a", "c"), (pair.First.PlayerId, pair.Second.PlayerId));
    }

    [Fact]
    public void Window_grows_while_waiting()
    {
        QueueEntry[] queue = [E("a", 1200), E("b", 1700)];
        Assert.Empty(Matcher.Pair(queue, 10_000));
        Assert.Single(Matcher.Pair(queue, 20_000));
    }

    [Fact]
    public void Nobody_is_paired_twice()
    {
        var pairs = Matcher.Pair(Enumerable.Range(0, 101).Select(i => E("p" + i, 1200 + i, i)), 1000);
        Assert.Equal(50, pairs.Count);
        Assert.Equal(100, pairs.SelectMany(p => new[] { p.First.PlayerId, p.Second.PlayerId }).Distinct().Count());
    }
}
