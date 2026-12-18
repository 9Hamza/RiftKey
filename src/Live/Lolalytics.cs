using System;
using System.Collections.Generic;
using System.Linq;

namespace RiftKey
{
    /// <summary>Lolalytics' public counter table: one champion in one lane against everyone it meets there.</summary>
    internal static class Lolalytics
    {
        private const string Service = "https://a1.lolalytics.com/mega/";

        private static readonly Dictionary<string, string> Lanes = new Dictionary<string, string>
        {
            ["top"] = "top", ["jungle"] = "jungle", ["mid"] = "middle", ["adc"] = "bottom", ["support"] = "support"
        };

        /// <summary>Its name for a champion is Riot's file name in small letters, with one exception.</summary>
        private static string NameOf(Champion champion) => champion.File == "MonkeyKing" ? "wukong" : champion.File.ToLowerInvariant();

        /// <summary><paramref name="patch"/> is written like 16.24.</summary>
        public static string CounterUrl(string patch, Champion champion, string role, string rank) =>
            $"{Service}?ep=counter&v=1&patch={patch}&c={Uri.EscapeDataString(NameOf(champion))}&lane={Lanes[role]}&tier={StatRanks.Lolalytics(rank)}&queue=ranked&region=all";

        /// <summary>
        /// The champion's own record against each opponent. This site's win rates sit a point or two above the others
        /// because of which games it counts, and it says by how much, so that is taken off before the numbers are mixed.
        /// </summary>
        public static Dictionary<int, Record> ReadCounters(string text)
        {
            var answer = Json.ParseObject(text);
            var stats = answer.Map("stats") ?? throw new FormatException("Lolalytics sent no counters");
            var average = stats.Number("avgWr");
            var lift = average >= 45 && average <= 55 ? average - 50 : 0;
            return answer.Items("counters").Where(c => c.Whole("n") > 0 && c.Whole("cid") > 0).GroupBy(c => c.Whole("cid")).ToDictionary(g => g.Key, g =>
            {
                var games = g.First().Whole("n");
                var rate = Math.Max(0, Math.Min(100, g.First().Number("vsWr") - lift)) / 100;
                return new Record { Games = games, Wins = (int)Math.Round(games * rate) };
            });
        }
    }
}
