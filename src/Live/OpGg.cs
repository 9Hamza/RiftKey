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
    internal sealed class OpGg : IDisposable
    {
        private const string Service = "https://mcp-api.op.gg/mcp", DataDragon = "https://ddragon.leagueoflegends.com/";
        private const int AtOnce = 2, TimeoutSeconds = 15, MaxAnswerBytes = 8 * 1024 * 1024;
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

        /// <summary>The patch number and the champion list in one text, so both can be saved together.</summary>
        public async Task<string> ChampionsTextAsync()
        {
            var versions = Json.ParseAny(await _http.GetStringAsync(DataDragon + "api/versions.json")) as object[];
            var version = versions?.FirstOrDefault() as string ?? throw new FormatException("Riot sent no patch number");
            var champions = Json.ParseObject(await _http.GetStringAsync($"{DataDragon}cdn/{version}/data/en_US/champion.json"));
            return Json.Compact(new { version, champions });
        }

        public static Champions ReadChampions(string text)
        {
            var saved = Json.ParseObject(text);
            return Champions.Parse(saved.Text("version"), saved.Map("champions") ?? throw new FormatException("Riot sent no champions"));
        }

        // ---- Questions for OP.GG ----

        public Task<string> StandingsTextAsync() => Ask("lol_list_lane_meta_champions", new
        {
            position = "all",
            desired_output_fields = Roles.All.Select(r => $"data.positions.{r}[].{{champion,win_rate,role_rate,pick_rate,play,tier}}")
        });

        internal static Dictionary<string, List<Standing>> ReadStandings(Dictionary<string, object> answer, Champions champions)
        {
            var positions = answer.Map("data").Map("positions") ?? throw new FormatException("OP.GG sent no roles");
            return Roles.All.ToDictionary(role => role, role => positions.Items(role)
                .Select(s => new { Entry = s, Champion = champions.Find(s.Text("champion")) })
                .Where(s => s.Champion != null)
                .Select(s => new Standing
                {
                    Champion = s.Champion.Id, Games = s.Entry.Whole("play"), Tier = s.Entry.Whole("tier"),
                    WinRate = s.Entry.Number("win_rate"), RoleRate = s.Entry.Number("role_rate"), PickRate = s.Entry.Number("pick_rate")
                }).ToList());
        }

        public Task<string> GuideTextAsync(Champion champion, Champion opponent, string role) => Ask("lol_get_lane_matchup_guide",
            new { position = role, my_champion = champion.Question, opponent_champion = opponent.Question });

        internal static Matchup ReadMatchup(Dictionary<string, object> answer)
        {
            var data = answer.Map("data") ?? throw new FormatException("OP.GG sent no matchup");
            var runes = data.Items("runes").FirstOrDefault();
            int[] Ids(Dictionary<string, object> from, string key) => from.List(key).Select(id => (int)Json.ToNumber(id)).ToArray();
            int[] Most(string key) => Ids(data.Items(key).FirstOrDefault(), "ids");
            return new Matchup
            {
                Tip = DropDashes(data.Text("opponent_champion_tip")),
                LaneWinner = data.Text("lane_advantage_champion"), DuelWinner = data.Text("lane_solo_kill_advantage_champion"),
                Raw = new RawSetup
                {
                    PrimaryTree = runes.Whole("primary_page_id"), SecondaryTree = runes.Whole("secondary_page_id"),
                    Perks = Ids(runes, "primary_rune_ids").Concat(Ids(runes, "secondary_rune_ids")).ToArray(), Shards = Ids(runes, "stat_mod_ids"),
                    Spells = Most("summoner_spells"), Start = Most("starter_items"), Core = Most("core_items"), Boots = Most("boots").FirstOrDefault(),
                    Skills = data.Items("skill_masteries").FirstOrDefault().List("ids").OfType<string>().ToArray()
                },
                Against = data.Items("counters").GroupBy(c => c.Whole("champion_id"))
                    .ToDictionary(g => g.Key, g => new Record { Games = g.First().Whole("play"), Wins = g.First().Whole("win") })
            };
        }

        /// <summary>OP.GG's tips chain abilities with dashes, which RiftKey never shows: (W)-(E) becomes (W), (E).</summary>
        private static string DropDashes(string tip) => Regex.Replace(
            Regex.Replace(tip, @"\s+[-\u2013\u2014]+\s+|(?<=[\])])[-\u2013\u2014]+(?=[\[(])", ", "), @"(?<=\w)[-\u2013\u2014]+(?=\w)", " ");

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

        /// <summary>Solo and Flex as OP.GG last saw them. Null when it does not know the player.</summary>
        public async Task<AccountRanks> GetRanksAsync(Person person)
        {
            var text = await Ask("lol_get_summoner_profile", new
            {
                game_name = person.Name, tag_line = person.Tag, region = person.Server,
                desired_output_fields = new[] { "data.summoner.league_stats[].{game_type,win,lose}", "data.summoner.league_stats[].tier_info.{tier,division,lp}" }
            }, "Summoner not found");
            return text == null ? null : ReadRanks(OpGgText.Parse(text));
        }

        internal static AccountRanks ReadRanks(Dictionary<string, object> answer)
        {
            var summoner = answer.Map("data").Map("summoner") ?? throw new FormatException("OP.GG sent no player");
            QueueRank Queue(string name)
            {
                var row = summoner.Items("league_stats").FirstOrDefault(l => l.Text("game_type") == name);
                var tier = row.Map("tier_info");
                return QueueRank.From(tier.Text("tier"), tier.Whole("division"), tier.Whole("lp"), row.Whole("win"), row.Whole("lose"));
            }
            return new AccountRanks { Solo = Queue("SOLORANKED"), Flex = Queue("FLEXRANKED") };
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
