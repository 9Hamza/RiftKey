using System;
using System.Collections.Generic;
using System.Linq;

namespace RiftKey
{
    /// <summary>
    /// The groups of ranks the stats sites count games in. Single ranks at the top have few games,
    /// so those players get a wider group, and any small group can fall back on the next wider one.
    /// </summary>
    internal static class StatRanks
    {
        public const string Default = "emerald_plus", Overall = "overall";

        private static readonly Dictionary<string, int> UGgIds = new Dictionary<string, int>
        {
            ["iron"] = 15, ["bronze"] = 7, ["silver"] = 6, ["gold"] = 5, ["platinum"] = 4, ["emerald"] = 16, ["diamond"] = 3,
            ["master_plus"] = 14, ["diamond_plus"] = 11, ["emerald_plus"] = 17, ["platinum_plus"] = 10, [Overall] = 8
        };

        private static readonly Dictionary<string, string> Next = new Dictionary<string, string>
        {
            ["iron"] = Overall, ["bronze"] = Overall, ["silver"] = Overall, ["gold"] = Overall, ["platinum"] = "platinum_plus",
            ["emerald"] = "emerald_plus", ["diamond"] = "diamond_plus", ["master_plus"] = "diamond_plus",
            ["diamond_plus"] = "emerald_plus", ["emerald_plus"] = "platinum_plus", ["platinum_plus"] = Overall
        };

        private static readonly Dictionary<string, string> Labels = new Dictionary<string, string>
        {
            ["master_plus"] = "Master and above", ["diamond_plus"] = "Diamond and above", ["emerald_plus"] = "Emerald and above",
            ["platinum_plus"] = "Platinum and above", [Overall] = "all ranks"
        };

        public static bool IsKnown(string rank) => rank != null && UGgIds.ContainsKey(rank);

        /// <summary>The group for a player's tier, then ever wider ones. An unranked player starts where the sites do.</summary>
        public static List<string> Ladder(string tier)
        {
            var start = (tier ?? "").ToLowerInvariant();
            if (start == "master" || start == "grandmaster" || start == "challenger") start = "master_plus";
            return From(start);
        }

        /// <summary>This group, then ever wider ones.</summary>
        public static List<string> From(string rank)
        {
            var ladder = new List<string> { IsKnown(rank) ? rank : Default };
            while (Next.TryGetValue(ladder.Last(), out var wider)) ladder.Add(wider);
            return ladder;
        }

        public static string UGg(string rank) => UGgIds[IsKnown(rank) ? rank : Default].ToString();

        public static string Lolalytics(string rank) => !IsKnown(rank) ? Default : rank == Overall ? "all" : rank;

        public static string Label(string rank) =>
            !IsKnown(rank) ? Labels[Default] : Labels.TryGetValue(rank, out var label) ? label : char.ToUpperInvariant(rank[0]) + rank.Substring(1);
    }
}
