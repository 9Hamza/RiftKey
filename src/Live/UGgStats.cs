using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RiftKey
{
    /// <summary>
    /// Reads u.gg's public stats files. Nothing in them is named, it is all positions in lists,
    /// so every reader here checks what it gets and says so when the shape is not the one it knows.
    /// </summary>
    internal static class UGgStats
    {
        public const string PatchesUrl = "https://static.bigbrain.gg/assets/lol/riot_patch_update/prod/ugg/patches.json";
        public const string Api = "https://u.gg/api";
        private const string Files = "https://stats2.u.gg/lol/1.5/", FileVersion = "1.5.0", World = "12";
        private const int SoloQueue = 420, EveryRole = 7;

        private static readonly Dictionary<string, string> RoleIds = new Dictionary<string, string>
        {
            ["jungle"] = "1", ["support"] = "2", ["adc"] = "3", ["top"] = "4", ["mid"] = "5"
        };

        private static readonly Dictionary<string, string> ListRoles = new Dictionary<string, string>
        {
            ["top"] = "top", ["jungle"] = "jungle", ["mid"] = "mid", ["adc"] = "adc", ["support"] = "supp"
        };

        public static string RankingUrl(string patch, string rank) => $"{Files}champion_ranking/world/{patch}/ranked_solo_5x5/{rank}/{FileVersion}.json";

        /// <summary><paramref name="kind"/> is matchups or overview.</summary>
        public static string FileUrl(string kind, string patch, int champion) => $"{Files}{kind}/{patch}/ranked_solo_5x5/{champion}/{FileVersion}.json";

        /// <summary>Newest first, written like 16_24.</summary>
        public static string[] ReadPatches(string text)
        {
            var patches = (Json.ParseAny(text) as object[] ?? new object[0]).OfType<string>().Where(p => Regex.IsMatch(p, @"^\d+_\d+$")).ToArray();
            return patches.Length > 0 ? patches : throw new FormatException("u.gg sent no patches");
        }

        private static object[] Row(object value) => value as object[] ?? throw new FormatException("u.gg sent a list in a new shape");

        private static int Int(object value) => (int)Json.ToNumber(value);

        private static int[] Ints(object value) => Row(value).Select(v => v is string s ? int.Parse(s) : Int(v)).ToArray();

        // ---- Every champion in every role, for one group of ranks ----

        public static Dictionary<string, List<Standing>> ReadStandings(string text)
        {
            var parts = Row(Json.ParseAny(text));
            if (parts.Length < 2 || !(parts[0] is Dictionary<string, object> roles)) throw new FormatException("u.gg sent no champion list");
            var rows = Roles.All.ToDictionary(role => role, role => Row(roles[ListRoles[role]]).Select(Row).Where(r => r.Length >= 4).ToList());
            var everywhere = rows.Values.SelectMany(r => r).GroupBy(r => Convert.ToString(r[0])).ToDictionary(g => g.Key, g => g.Sum(r => Json.ToNumber(r[3])));
            var matches = (parts[1] as Dictionary<string, object>)?.Number("total_matches") ?? 0;
            return rows.ToDictionary(role => role.Key, role =>
            {
                var games = matches > 0 ? matches : role.Value.Sum(r => Json.ToNumber(r[3])) / 2;
                return role.Value.Where(r => Json.ToNumber(r[3]) > 0).Select(r => ReadStanding(r, games, everywhere)).ToList();
            });
        }

        private static Standing ReadStanding(object[] row, double matches, Dictionary<string, double> everywhere)
        {
            var games = Json.ToNumber(row[3]);
            var standing = new Standing
            {
                Champion = int.Parse(Convert.ToString(row[0])), Games = (int)games, WinRate = Json.ToNumber(row[2]) / games,
                RoleRate = games / everywhere[Convert.ToString(row[0])], PickRate = matches > 0 ? games / matches : 0
            };
            standing.Tier = TierOf(standing);
            foreach (var worst in Row(row[1]).Select(Row).Where(w => w.Length >= 3 && Int(w[2]) > 0))
                standing.Worst[Int(worst[0])] = new Record { Games = Int(worst[2]), Wins = Int(worst[2]) - Int(worst[1]) };
            return standing;
        }

        /// <summary>One for the strongest picks down to five, from win rate with a little for being picked a lot.</summary>
        private static int TierOf(Standing s)
        {
            const double pickCounts = .15, pickMost = 10;
            var score = (s.WinRate - .5) * 100 + Math.Min(s.PickRate * 100, pickMost) * pickCounts;
            return score >= 2.5 ? 1 : score >= 1.2 ? 2 : score >= -.3 ? 3 : score >= -1.5 ? 4 : 5;
        }

        // ---- One champion against every opponent ----

        /// <summary>The file is three megabytes. This keeps the worldwide numbers and the three columns RiftKey uses.</summary>
        public static string TrimMatchups(string text)
        {
            var world = Json.ParseObject(text).Map(World) ?? throw new FormatException("u.gg sent no worldwide matchups");
            return Json.Compact(world.ToDictionary(rank => rank.Key, rank => ((Dictionary<string, object>)rank.Value).ToDictionary(role => role.Key,
                role => Row(Row(role.Value)[0]).Select(Row).Where(r => r.Length >= 3).Select(r => new[] { r[0], r[1], r[2] }).ToList())));
        }

        /// <summary>The champion's own record against each opponent. The file counts the opponent's wins.</summary>
        public static Dictionary<int, Record> ReadMatchups(Dictionary<string, object> trimmed, string rank, string role) =>
            (trimmed.Map(StatRanks.UGg(rank))?.List(RoleIds[role]) ?? new object[0]).Select(Row).Where(r => Int(r[2]) > 0).GroupBy(r => Int(r[0]))
                .ToDictionary(g => g.Key, g => new Record { Games = Int(g.First()[2]), Wins = Int(g.First()[2]) - Int(g.First()[1]) });

        // ---- What most players bring on one champion ----

        public static string TrimOverview(string text) =>
            Json.Compact(Json.ParseObject(text).Map(World) ?? throw new FormatException("u.gg sent no worldwide builds"));

        /// <summary>Null when this champion has no build for that rank and role.</summary>
        public static RawSetup ReadOverview(Dictionary<string, object> trimmed, string rank, string role)
        {
            var block = trimmed.Map(StatRanks.UGg(rank))?.List(RoleIds[role]);
            if (block == null || block.Length == 0 || !(block[0] is object[] data) || data.Length < 9) return null;
            object[] Part(int at, int needs) => data[at] is object[] part && part.Length >= needs ? part : null;
            var runes = Part(0, 5);
            var skills = Part(4, 4);
            if (runes == null || skills == null) return null;
            return new RawSetup
            {
                PrimaryTree = Int(runes[2]), SecondaryTree = Int(runes[3]), Perks = Ints(runes[4]),
                Spells = Part(1, 3) == null ? new int[0] : Ints(Row(data[1])[2]),
                Start = Part(2, 3) == null ? new int[0] : Ints(Row(data[2])[2]),
                Core = Part(3, 3) == null ? new int[0] : Ints(Row(data[3])[2]),
                Skills = (skills[3] as string ?? "").Select(c => c.ToString()).ToArray(),
                Shards = Part(8, 3) == null ? new int[0] : Ints(Row(data[8])[2])
            };
        }

        // ---- The champions one player really plays ----

        public static object PoolQuestion(string region, Person who)
        {
            var fields = $"(queueType: [{SoloQueue}], riotUserName: $riotUserName, riotTagLine: $riotTagLine, regionId: $regionId, role: {EveryRole}, seasonId: SEASON)"
                + " { basicChampionPerformances { championId totalMatches wins } }";
            var seasons = string.Join(" ", Enumerable.Range(RankSites.FirstSeason, RankSites.SeasonsAhead)
                .Select(s => $"s{s}: fetchPlayerStatistics" + fields.Replace("SEASON", s.ToString())));
            return new
            {
                query = "query P($regionId: String!, $riotUserName: String!, $riotTagLine: String!) { " + seasons + " }",
                variables = new { regionId = region, riotUserName = who.Name, riotTagLine = who.Tag }
            };
        }

        /// <summary>The newest season that holds anything. Null when u.gg does not know the player.</summary>
        public static Dictionary<int, Record> ReadPool(Dictionary<string, object> answer)
        {
            if (answer.Items("errors").Any(e => e.Text("message") == "player_info_not_found")) return null;
            var data = answer.Map("data") ?? throw new FormatException("u.gg sent no champion pool");
            var rows = data.Keys.OrderByDescending(k => k, StringComparer.Ordinal)
                .Select(k => data.Items(k).SelectMany(s => s.Items("basicChampionPerformances")).Where(c => c.Whole("totalMatches") > 0).ToList())
                .FirstOrDefault(r => r.Count > 0) ?? new List<Dictionary<string, object>>();
            return rows.GroupBy(c => c.Whole("championId")).ToDictionary(g => g.Key,
                g => new Record { Games = g.Sum(c => c.Whole("totalMatches")), Wins = g.Sum(c => c.Whole("wins")) });
        }
    }
}
