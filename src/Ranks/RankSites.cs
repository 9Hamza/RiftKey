using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace RiftKey
{
    internal interface IRankSource : IDisposable
    {
        /// <summary>
        /// Asks the stats sites one after another. With <paramref name="pressUpdate"/> each site is first told to fetch
        /// fresh numbers from Riot, the same as pressing its Update button. Null when no site knows the player.
        /// Throws when none could be reached.
        /// </summary>
        Task<AccountRanks> ReadAsync(Person who, bool pressUpdate);
    }

    /// <summary>A site that said no for now. It is left alone for the rest of the session.</summary>
    internal sealed class SiteRefusedException : Exception
    {
        public SiteRefusedException(string site) : base(site + " is not answering right now") { }
    }

    /// <summary>
    /// u.gg first, then dpm.lol, then OP.GG. All three are asked through the same public addresses their own
    /// pages use, with no key, one request at a time and under RiftKey's own name.
    /// </summary>
    internal sealed class RankSites : IRankSource
    {
        private const string UGg = "https://u.gg/api", Dpm = "https://dpm.lol/v1/players/";
        private const int TimeoutSeconds = 20, MaxAnswerBytes = 2 * 1024 * 1024, SettleMs = 1800, BetweenMs = 300, BlankVotes = 2;
        // u.gg counts seasons by number and answers with blanks for a wrong one, so the next ones are asked along
        internal const int FirstSeason = 26, SeasonsAhead = 3;

        internal static readonly Dictionary<string, string> UGgRegions = new Dictionary<string, string>
        {
            ["NA"] = "na1", ["EUW"] = "euw1", ["EUNE"] = "eun1", ["KR"] = "kr", ["BR"] = "br1", ["LAN"] = "la1", ["LAS"] = "la2",
            ["OCE"] = "oc1", ["TR"] = "tr1", ["RU"] = "ru", ["JP"] = "jp1", ["ME"] = "me1", ["SEA"] = "sg2", ["TW"] = "tw2", ["VN"] = "vn2"
        };

        private readonly HttpClient _http;
        private readonly OpGg _opGg;
        private readonly Log _log;
        private readonly HashSet<string> _refused = new HashSet<string>();

        public RankSites(OpGg opGg, Log log)
        {
            _opGg = opGg;
            _log = log;
            _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                Timeout = TimeSpan.FromSeconds(TimeoutSeconds), MaxResponseContentBufferSize = MaxAnswerBytes
            };
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"RiftKey/{Program.Version} (personal account switcher)");
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        }

        public void Dispose() => _http.Dispose();

        public async Task<AccountRanks> ReadAsync(Person who, bool pressUpdate)
        {
            var sites = new (string Name, Func<Task<AccountRanks>> Read)[]
            {
                ("u.gg", () => FromUGg(who, pressUpdate)),
                ("dpm.lol", () => FromDpm(who, pressUpdate)),
                ("OP.GG", () => _opGg.GetRanksAsync(who))
            };
            AccountRanks blank = null;
            Exception failure = null;
            int blanks = 0, answered = 0;
            foreach (var site in sites.Where(s => !_refused.Contains(s.Name)))
            {
                if (answered++ > 0) await Task.Delay(BetweenMs);
                try
                {
                    var ranks = await site.Read();
                    if (ranks == null) { blanks++; continue; }
                    ranks.Source = site.Name;
                    if (ranks.HasRank) return ranks;
                    // One site saying unranked can just be behind, so a second one is asked before it is believed
                    blank = blank ?? ranks;
                    if (++blanks >= BlankVotes) break;
                }
                catch (SiteRefusedException ex)
                {
                    _refused.Add(site.Name);
                    _log.Write(ex.Message);
                    failure = ex;
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is FormatException || ex is ArgumentException)
                {
                    _log.Write($"{site.Name} could not be read: {ex.GetType().Name}"); // never the message: it can repeat a player's name
                    failure = ex;
                }
            }
            if (blank != null || blanks > 0) return blank;
            throw failure ?? new HttpRequestException("No stats site could be reached");
        }

        // ---- u.gg ----

        private async Task<AccountRanks> FromUGg(Person who, bool pressUpdate)
        {
            if (!UGgRegions.TryGetValue(who.Server, out var region)) return null;
            var variables = new { regionId = region, riotUserName = who.Name, riotTagLine = who.Tag };
            if (pressUpdate)
            {
                const string update = "query U($regionId: String!, $riotUserName: String!, $riotTagLine: String!) { updatePlayerProfile(regionId: $regionId, riotUserName: $riotUserName, riotTagLine: $riotTagLine) { success errorReason } }";
                await Post(UGg, "u.gg", new { query = update, variables });
                await Task.Delay(SettleMs);
            }
            const string fields = "(riotUserName: $riotUserName, riotTagLine: $riotTagLine, regionId: $regionId, seasonId: SEASON) { rankScores { queueType tier rank lp wins losses } }";
            var seasons = string.Join(" ", Enumerable.Range(FirstSeason, SeasonsAhead).Select(s => $"s{s}: fetchProfileRanks" + fields.Replace("SEASON", s.ToString())));
            var read = "query R($regionId: String!, $riotUserName: String!, $riotTagLine: String!) { " + seasons + " }";
            return ReadUGg(Json.ParseObject(await Post(UGg, "u.gg", new { query = read, variables })));
        }

        /// <summary>The newest season that holds anything. Null when u.gg does not know the player.</summary>
        internal static AccountRanks ReadUGg(Dictionary<string, object> answer)
        {
            var data = answer.Map("data");
            if (answer.Items("errors").Any(e => e.Text("message") == "player_info_not_found")) return null;
            if (data == null) throw new FormatException("u.gg sent no ranks");
            var rows = data.Keys.OrderByDescending(k => k, StringComparer.Ordinal)
                .Select(k => data.Map(k).Items("rankScores").Where(r => r.Text("queueType").Length > 0).ToList())
                .FirstOrDefault(r => r.Count > 0) ?? new List<Dictionary<string, object>>();
            QueueRank Queue(string name)
            {
                var row = rows.FirstOrDefault(r => r.Text("queueType") == name);
                return QueueRank.From(row.Text("tier"), QueueRank.DivisionFrom(row.Text("rank")), row.Whole("lp"), row.Whole("wins"), row.Whole("losses"));
            }
            return new AccountRanks { Solo = Queue("ranked_solo_5x5"), Flex = Queue("ranked_flex_sr") };
        }

        // ---- dpm.lol ----

        private async Task<AccountRanks> FromDpm(Person who, bool pressUpdate)
        {
            var search = $"{Dpm}search?gameName={Uri.EscapeDataString(who.Name)}&tagLine={Uri.EscapeDataString(who.Tag)}";
            var found = await Get(search, "dpm.lol");
            if (found == null) return null;
            var player = Json.ParseObject(found);
            var id = player.Text("puuid");
            if (pressUpdate && id.Length > 0 && id.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_'))
            {
                await Get($"{Dpm}{id}/update", "dpm.lol"); // answers once its own refresh is through
                player = Json.ParseObject(await Get(search, "dpm.lol") ?? found);
            }
            return ReadDpm(player);
        }

        /// <summary>dpm.lol only lists the queues a player has a rank in.</summary>
        internal static AccountRanks ReadDpm(Dictionary<string, object> player)
        {
            if (player == null || player.Text("puuid").Length == 0) return null;
            QueueRank Queue(string name)
            {
                var row = player.Items("ranks").FirstOrDefault(r => r.Text("queue") == name);
                return QueueRank.From(row.Text("tier"), QueueRank.DivisionFrom(row.Text("rank")), row.Whole("leaguePoints"), row.Whole("wins"), row.Whole("losses"));
            }
            return new AccountRanks { Solo = Queue("RANKED_SOLO_5x5"), Flex = Queue("RANKED_FLEX_SR") };
        }

        // ---- Asking ----

        private async Task<string> Post(string url, string site, object body)
        {
            using (var content = new StringContent(Json.Compact(body), Encoding.UTF8, "application/json"))
            using (var response = await _http.PostAsync(url, content))
                return await Read(response, site);
        }

        /// <summary>Null when the site has no such page.</summary>
        private async Task<string> Get(string url, string site)
        {
            using (var response = await _http.GetAsync(url))
                return await Read(response, site);
        }

        private static async Task<string> Read(HttpResponseMessage response, string site)
        {
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429) throw new SiteRefusedException(site);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }
    }

#if SANDBOX
    /// <summary>Made up ranks for trying the page out, so no real site hears about made up players.</summary>
    internal sealed class PretendRanks : IRankSource
    {
        public void Dispose() { }

        public async Task<AccountRanks> ReadAsync(Person who, bool pressUpdate)
        {
            await Task.Delay(pressUpdate ? 350 : 120);
            if (Environment.GetEnvironmentVariable("RIFTKEY_PRETEND_RANKS") == "fail") throw new HttpRequestException("pretend");
            var seed = who.Name.Sum(c => c) + (pressUpdate ? 1 : 0);
            QueueRank Make(int n) => n % 4 == 0 ? new QueueRank()
                : QueueRank.From(QueueRank.Tiers[n % QueueRank.Tiers.Length], 1 + n % 4, n * 7 % 100, 40 + n % 200, 35 + n * 3 % 180);
            return new AccountRanks { Solo = Make(seed), Flex = Make(seed / 3 + 1), Source = "u.gg" };
        }
    }
#endif
}
