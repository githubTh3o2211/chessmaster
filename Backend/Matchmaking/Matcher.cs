using ChessMaster.Data;

namespace ChessMaster.Matchmaking;

/// <summary>Reine Paarungslogik, ohne Redis testbar.</summary>
public static class Matcher
{
    /// <summary>Erlaubter Wertungsabstand: beginnt bei 100 und waechst um 20 je Sekunde Wartezeit.</summary>
    public static int Window(QueueEntry e, long now) => 100 + (int)Math.Min(4000, Math.Max(0, now - e.Since) / 1000 * 20);

    public static List<(QueueEntry First, QueueEntry Second)> Pair(IEnumerable<QueueEntry> queue, long now)
    {
        var result = new List<(QueueEntry, QueueEntry)>();
        foreach (var pool in queue.GroupBy(e => (e.BaseSeconds, e.IncrementSeconds, e.Rated)))
        {
            // Wer am laengsten wartet, waehlt zuerst den passendsten Gegner.
            var waiting = pool.OrderBy(e => e.Since).ToList();
            while (waiting.Count > 1)
            {
                var first = waiting[0];
                waiting.RemoveAt(0);
                var best = waiting.Where(e => Math.Abs(e.Rating - first.Rating) <= Math.Max(Window(first, now), Window(e, now))).MinBy(e => Math.Abs(e.Rating - first.Rating));
                if (best == null) continue;
                waiting.Remove(best);
                result.Add((first, best));
            }
        }
        return result;
    }
}
