using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RiftKey
{
    /// <summary>Asks OP.GG's public service, which needs no key, and Riot's public champion list.</summary>
    internal sealed class OpGg : IStats, IDisposable
    {
        private const string Service = "https://mcp-api.op.gg/mcp", DataDragon = "https://ddragon.leagueoflegends.com/";
        private const int AtOnce = 5, TimeoutSeconds = 15, MaxAnswerBytes = 8 * 1024 * 1024;
        private readonly HttpClient _http;
        private readonly SemaphoreSlim _turn = new SemaphoreSlim(AtOnce);

        public OpGg()
        {
            _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, MaxConnectionsPerServer = AtOnce, UseCookies = false })
            {
                Timeout = TimeSpan.FromSeconds(TimeoutSeconds), MaxResponseContentBufferSize = MaxAnswerBytes
            };
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "RiftKey/" + Program.Version);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
        }

        public void Dispose() => _http.Dispose();

        // ---- Riot's champion list ----

        public static string IconUrl(string version, Champion champion) => $"{DataDragon}cdn/{version}/img/champion/{champion.File}.png";

        public static bool IsIconUrl(string url) =>
            url.StartsWith(DataDragon + "cdn/", StringComparison.Ordinal) && url.EndsWith(".png", StringComparison.Ordinal);

        public async Task<Champions> GetChampionsAsync()
        {
            var versions = Json.ParseAny(await _http.GetStringAsync(DataDragon + "api/versions.json")) as object[];
            var version = versions?.FirstOrDefault() as string ?? throw new FormatException("Riot sent no patch number");
            return Champions.Parse(version, Json.ParseObject(await _http.GetStringAsync($"{DataDragon}cdn/{version}/data/en_US/champion.json")));
        }

        // ---- Questions for OP.GG ----

        public async Task<Dictionary<string, List<Standing>>> GetStandingsAsync(Champions champions) =>
            ReadStandings(OpGgText.Parse(await Ask("lol_list_lane_meta_champions", new
            {
                position = "all",
                desired_output_fields = Roles.All.Select(r => $"data.positions.{r}[].{{champion,win_rate,role_rate,play,tier}}")
            })), champions);

        internal static Dictionary<string, List<Standing>> ReadStandings(Dictionary<string, object> answer, Champions champions)
        {
            var positions = answer.Map("data").Map("positions") ?? throw new FormatException("OP.GG sent no roles");
            return Roles.All.ToDictionary(role => role, role => positions.Items(role)
                .Select(s => new { Entry = s, Champion = champions.Find(s.Text("champion")) })
                .Where(s => s.Champion != null)
                .Select(s => new Standing
                {
                    Champion = s.Champion.Id, Games = s.Entry.Whole("play"), Tier = s.Entry.Whole("tier"),
                    WinRate = s.Entry.Number("win_rate"), RoleRate = s.Entry.Number("role_rate")
                }).ToList());
        }

        public async Task<Matchup> GetMatchupAsync(Champion champion, Champion opponent, string role) =>
            ReadMatchup(Json.ParseObject(await Ask("lol_get_lane_matchup_guide",
                new { position = role, my_champion = champion.Question, opponent_champion = opponent.Question })));

        internal static Matchup ReadMatchup(Dictionary<string, object> answer)
        {
            var data = answer.Map("data") ?? throw new FormatException("OP.GG sent no matchup");
            return new Matchup
            {
                Tip = DropDashes(data.Text("opponent_champion_tip")),
                LaneWinner = data.Text("lane_advantage_champion"), DuelWinner = data.Text("lane_solo_kill_advantage_champion"),
                Runes = ReadRunes(data.Items("runes").FirstOrDefault()), Spells = ReadNames(data, "summoner_spells", " and "),
                Start = ReadNames(data, "starter_items", ", "), Boots = ReadNames(data, "boots", ", "),
                Skills = ReadNames(data, "skill_masteries", ", then "),
                Against = data.Items("counters").GroupBy(c => c.Whole("champion_id"))
                    .ToDictionary(g => g.Key, g => new Record { Games = g.First().Whole("play"), Wins = g.First().Whole("win") })
            };
        }

        /// <summary>OP.GG's tips chain abilities with dashes, which RiftKey never shows: (W)-(E) becomes (W), (E).</summary>
        private static string DropDashes(string tip) => Regex.Replace(
            Regex.Replace(tip, @"\s+[-\u2013\u2014]+\s+|(?<=[\])])[-\u2013\u2014]+(?=[\[(])", ", "), @"(?<=\w)[-\u2013\u2014]+(?=\w)", " ");

        /// <summary>The most played choice, with repeats counted: 2 Health Potion.</summary>
        private static string ReadNames(Dictionary<string, object> data, string key, string between) =>
            DropDashes(string.Join(between, data.Items(key).FirstOrDefault().List("ids_names").OfType<string>().GroupBy(n => n)
                .Select(g => g.Count() > 1 ? $"{g.Count()} {g.Key}s" : g.Key)));

        private static string ReadRunes(Dictionary<string, object> page)
        {
            var main = page.List("primary_rune_names").OfType<string>().FirstOrDefault();
            return main == null ? "" : $"{main} with {page.Text("secondary_page_name")}";
        }

        public async Task<Profile> GetProfileAsync(Person person)
        {
            const string summoner = "data.summoner.";
            var text = await Ask("lol_get_summoner_profile", new
            {
                game_name = person.Name, tag_line = person.Tag, region = person.Server,
                desired_output_fields = new[]
                {
                    summoner + "league_stats[].{game_type,win,lose,is_hot_streak}",
                    summoner + "league_stats[].tier_info.{tier,division,lp}",
                    summoner + "most_champions.champion_stats[].{id,play,win,kill,death,assist}"
                }
            }, "Summoner not found");
            return text == null ? null : ReadProfile(OpGgText.Parse(text));
        }

        internal static Profile ReadProfile(Dictionary<string, object> answer)
        {
            var summoner = answer.Map("data").Map("summoner") ?? throw new FormatException("OP.GG sent no player");
            var solo = summoner.Items("league_stats").FirstOrDefault(l => l.Text("game_type") == "SOLORANKED");
            var tier = solo.Map("tier_info");
            var wins = solo.Whole("win");
            return new Profile
            {
                Tier = tier.Text("tier"), Division = tier.Whole("division"), Points = tier.Whole("lp"),
                Solo = new Record { Games = wins + solo.Whole("lose"), Wins = wins }, IsOnStreak = solo.Flag("is_hot_streak"),
                Champions = summoner.Map("most_champions").Items("champion_stats").GroupBy(c => c.Whole("id")).ToDictionary(g => g.Key, g => new Record
                {
                    Games = g.First().Whole("play"), Wins = g.First().Whole("win"),
                    Kills = g.First().Number("kill"), Deaths = g.First().Number("death"), Assists = g.First().Number("assist")
                })
            };
        }

        // ---- The service itself ----

        /// <summary>The answer's text. Null when OP.GG's error is the one given as <paramref name="missing"/>.</summary>
        private async Task<string> Ask(string tool, object arguments, string missing = null)
        {
            var body = Json.Compact(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = tool, arguments } });
            await _turn.WaitAsync();
            try
            {
                using (var content = new StringContent(body, Encoding.UTF8, "application/json"))
                using (var response = await _http.PostAsync(Service, content))
                {
                    var answer = await response.Content.ReadAsStringAsync();
                    if (response.Content.Headers.ContentType?.MediaType == "text/html") response.EnsureSuccessStatusCode();
                    return ReadAnswer(answer, missing);
                }
            }
            finally { _turn.Release(); }
        }

        /// <summary>The service answers in plain JSON, or the same JSON inside an event stream.</summary>
        internal static string ReadAnswer(string body, string missing)
        {
            var json = body.TrimStart().StartsWith("{", StringComparison.Ordinal) ? body
                : body.Split('\n').LastOrDefault(l => l.StartsWith("data:", StringComparison.Ordinal))?.Substring(5);
            Dictionary<string, object> answer;
            try { answer = Json.ParseObject(json ?? ""); }
            catch (ArgumentException ex) { throw new FormatException("OP.GG sent something that is not JSON", ex); }
            var error = answer.Map("error").Text("message");
            if (missing != null && error.StartsWith(missing, StringComparison.OrdinalIgnoreCase)) return null;
            var result = answer.Map("result");
            var text = result.Items("content").FirstOrDefault().Text("text");
            if (text.Length == 0 || result.Flag("isError")) throw new FormatException("OP.GG could not answer"); // its own words can repeat a player's name
            return text;
        }
    }
}
