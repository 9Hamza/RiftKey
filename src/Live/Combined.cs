using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace RiftKey
{
    /// <summary>
    /// Answers the Live page from several stats sites at once: u.gg, Lolalytics and OP.GG, with Riot's own files
    /// for names and pictures. Each site is asked gently and at most about once a day, and what it said is saved,
    /// so when one of them is down or changes, the rest carry on and the last known numbers still show.
    /// </summary>
    internal sealed class Combined : IStats
    {
        private static readonly TimeSpan StatsKeep = TimeSpan.FromHours(24), ListsKeep = TimeSpan.FromHours(6);
        private static readonly TimeSpan PatchKeep = TimeSpan.FromHours(3), FixedKeep = TimeSpan.FromDays(90);
        // Games in the mid lane: below the first a rank is too small to trust, below the second a patch has only just come out
        private const int EnoughGames = 100000, NewPatchGames = 300000;
        private const int EnoughLaneGames = 200, FewestLaneGames = 30;
        // OP.GG only counts Emerald and above, so it speaks more softly than the two that follow the player's rank
        private const double OpGgWeight = .5;

        private readonly OpGg _opGg;
        private readonly Web _web;
        private readonly SiteCache _cache;
        private readonly Log _log;
        private readonly HashSet<string> _noted = new HashSet<string>();
        private string _patch;
        private DateTime _patchAt;
        private GameData _gameData;
        private string _gameDataVersion;

        public Combined(OpGg opGg, Web web, SiteCache cache, Log log)
        {
            _opGg = opGg;
            _web = web;
            _cache = cache;
            _log = log;
        }

        /// <summary>Once for each site and kind of trouble. Only the kind is written: a site's own words can repeat a player's name.</summary>
        private void Note(string site, Exception ex)
        {
            var line = $"{site} could not answer ({ex.GetBaseException().GetType().Name}). Carrying on with the rest.";
            bool isNew;
            lock (_noted) isNew = _noted.Add(line);
            if (isNew) _log.Write(line);
        }

        // ---- Riot's own files ----

        public async Task<Champions> GetChampionsAsync() =>
            (await _cache.GetAsync("riot champions", ListsKeep, _opGg.ChampionsTextAsync, OpGg.ReadChampions)).Value;

        private async Task<GameData> GameDataAsync(string version)
        {
            if (_gameData != null && _gameDataVersion == version) return _gameData;
            var data = (await _cache.GetAsync($"riot gamedata {version}", FixedKeep, async () => GameData.Trim(
                await _web.GetAsync(GameData.RunesUrl(version)), await _web.GetAsync(GameData.SpellsUrl(version)), await _web.GetAsync(GameData.ItemsUrl(version))),
                text => GameData.Parse(version, text))).Value;
            _gameDataVersion = version;
            return _gameData = data;
        }

        private async Task<List<Named>> AbilitiesAsync(string version, Champion champion) =>
            (await _cache.GetAsync($"riot abilities {version} {champion.File}", FixedKeep,
                async () => GameData.TrimAbilities(version, champion, await _web.GetAsync(GameData.ChampionUrl(version, champion))), GameData.ReadAbilities)).Value;

        // ---- Every champion in every role ----

        public async Task<StandingsBook> GetStandingsAsync(Champions champions, string tier)
        {
            try
            {
                var patch = await PatchAsync();
                var ladder = StatRanks.Ladder(tier);
                foreach (var rank in ladder)
                {
                    var list = await RankingAsync(patch, rank);
                    if (rank != ladder.Last() && MidGames(list.Value) < EnoughGames) continue;
                    var known = list.Value.ToDictionary(r => r.Key, r => r.Value.Where(s => champions.Find(s.Champion) != null).ToList());
                    return new StandingsBook { Roles = known, Rank = rank, Source = "u.gg", IsStale = list.IsStale };
                }
            }
            catch (Exception ex) when (SiteCache.IsSiteTrouble(ex)) { Note("u.gg", ex); }
            var saved = await _cache.GetAsync("opgg standings", StatsKeep, _opGg.StandingsTextAsync, text => OpGg.ReadStandings(OpGgText.Parse(text), champions));
            return new StandingsBook { Roles = saved.Value, Rank = StatRanks.Default, Source = "OP.GG", IsStale = saved.IsStale };
        }

        private static int MidGames(Dictionary<string, List<Standing>> list) => list["mid"].Sum(s => s.Games);

        private Task<Cached<Dictionary<string, List<Standing>>>> RankingAsync(string patch, string rank) =>
            _cache.GetAsync($"ugg ranking {patch} {rank}", StatsKeep, () => _web.GetAsync(UGgStats.RankingUrl(patch, rank), true), UGgStats.ReadStandings);

        /// <summary>The newest patch, unless it came out so recently that the one before says more.</summary>
        private async Task<string> PatchAsync()
        {
            if (_patch != null && DateTime.UtcNow - _patchAt < PatchKeep) return _patch;
            var patches = (await _cache.GetAsync("ugg patches", PatchKeep, () => _web.GetAsync(UGgStats.PatchesUrl), UGgStats.ReadPatches)).Value;
            var patch = patches[0];
            if (patches.Length > 1)
            {
                try
                {
                    if (MidGames((await RankingAsync(patch, StatRanks.Overall)).Value) < NewPatchGames) patch = patches[1];
                }
                catch (Exception ex) when (SiteCache.IsSiteTrouble(ex) && !(ex is SiteRefusedException)) { patch = patches[1]; }
            }
            _patchAt = DateTime.UtcNow;
            return _patch = patch;
        }

        // ---- One champion against everyone in its lane ----

        private sealed class Part
        {
            public string Site;
            public double Weight;
            public Dictionary<int, Record> Rows;
            public bool IsStale;
        }

        public async Task<LaneTable> GetLaneAsync(Champion champion, Champion other, string role, string rank)
        {
            async Task<Part> Ask(string site, double weight, Func<Task<Cached<Dictionary<int, Record>>>> ask)
            {
                try
                {
                    var got = await ask();
                    return got.Value == null || got.Value.Count == 0 ? null : new Part { Site = site, Weight = weight, Rows = got.Value, IsStale = got.IsStale };
                }
                catch (Exception ex) when (SiteCache.IsSiteTrouble(ex))
                {
                    Note(site, ex);
                    return null;
                }
            }
            // Three different sites, so asking them side by side is still one question at a time for each
            var parts = (await Task.WhenAll(
                Ask("u.gg", 1, () => UGgLaneAsync(champion, role, rank)),
                Ask("Lolalytics", 1, () => LolalyticsLaneAsync(champion, role, rank)),
                other == null ? Task.FromResult<Part>(null) : Ask("OP.GG", OpGgWeight, async () =>
                {
                    var guide = await GuideAsync(champion, other, role);
                    return new Cached<Dictionary<int, Record>> { Value = guide.Value.Against, IsStale = guide.IsStale };
                }))).Where(p => p != null).ToList();
            if (parts.Count == 0) throw new HttpRequestException("No stats site could give this matchup");
            return new LaneTable
            {
                Against = Blend(parts.Select(p => new KeyValuePair<Dictionary<int, Record>, double>(p.Rows, p.Weight))),
                Sources = parts.Select(p => p.Site).ToList(), Stale = parts.Where(p => p.IsStale).Select(p => p.Site).ToList()
            };
        }

        /// <summary>
        /// One record for each opponent out of what every site counted. The sites watch the same games, so the
        /// win rate is their average, weighted by how many games each saw, and the size is the largest count, not the sum.
        /// </summary>
        internal static Dictionary<int, Record> Blend(IEnumerable<KeyValuePair<Dictionary<int, Record>, double>> parts)
        {
            var all = parts.ToList();
            return all.SelectMany(p => p.Key.Keys).Distinct().ToDictionary(id => id, id =>
            {
                var rows = all.Where(p => p.Key.ContainsKey(id)).Select(p => new { Row = p.Key[id], p.Value }).Where(r => r.Row.Games > 0).ToList();
                var solid = rows.Where(r => r.Row.Games >= FewestLaneGames).ToList();
                if (solid.Count > 0) rows = solid;
                if (rows.Count == 0) return new Record();
                var weight = rows.Sum(r => r.Value * r.Row.Games);
                var rate = rows.Sum(r => r.Value * r.Row.Wins) / weight;
                var games = rows.Max(r => r.Row.Games);
                return new Record { Games = games, Wins = (int)Math.Round(rate * games) };
            });
        }

        /// <summary>The player's own rank where it has enough games, and a wider group of ranks for the rarer opponents.</summary>
        private async Task<Cached<Dictionary<int, Record>>> UGgLaneAsync(Champion champion, string role, string rank)
        {
            var patch = await PatchAsync();
            var file = await _cache.GetAsync($"ugg matchups {patch} {champion.Id}", StatsKeep, async () =>
            {
                var text = await _web.GetAsync(UGgStats.FileUrl("matchups", patch, champion.Id), true);
                return await Task.Run(() => UGgStats.TrimMatchups(text));
            }, Json.ParseObject);
            var rows = new Dictionary<int, Record>();
            foreach (var group in StatRanks.From(rank))
                foreach (var row in UGgStats.ReadMatchups(file.Value, group, role))
                    if (!rows.TryGetValue(row.Key, out var known) || (known.Games < EnoughLaneGames && row.Value.Games > known.Games)) rows[row.Key] = row.Value;
            return new Cached<Dictionary<int, Record>> { Value = rows, IsStale = file.IsStale };
        }

        private async Task<Cached<Dictionary<int, Record>>> LolalyticsLaneAsync(Champion champion, string role, string rank)
        {
            var patch = (await PatchAsync()).Replace('_', '.');
            return await _cache.GetAsync($"lolalytics counter {patch} {champion.Id} {role} {rank}", StatsKeep,
                () => _web.GetAsync(Lolalytics.CounterUrl(patch, champion, role, rank)), Lolalytics.ReadCounters);
        }

        private Task<Cached<Matchup>> GuideAsync(Champion champion, Champion opponent, string role) =>
            _cache.GetAsync($"opgg guide {champion.Id} {opponent.Id} {role}", StatsKeep,
                () => _opGg.GuideTextAsync(champion, opponent, role), text => OpGg.ReadMatchup(Json.ParseObject(text)));

        // ---- One champion against one opponent ----

        public async Task<Matchup> GetMatchupAsync(Champion champion, Champion opponent, string role, string rank, string version)
        {
            Matchup guide = null;
            var source = "";
            if (opponent != null)
            {
                try
                {
                    guide = (await GuideAsync(champion, opponent, role)).Value;
                    source = "OP.GG, for this exact matchup";
                }
                catch (Exception ex) when (SiteCache.IsSiteTrouble(ex)) { Note("OP.GG", ex); }
            }
            var raw = guide?.Raw;
            if (raw == null || !raw.IsComplete)
            {
                try
                {
                    var usual = await UGgSetupAsync(champion, role, rank);
                    if (usual != null)
                    {
                        raw = usual;
                        source = $"u.gg, for {champion.Name} in this role";
                    }
                }
                catch (Exception ex) when (SiteCache.IsSiteTrouble(ex)) { Note("u.gg", ex); }
            }
            if (guide == null && raw == null) throw new HttpRequestException("No stats site could give this build");

            var result = new Matchup { LaneWinner = guide?.LaneWinner ?? "", DuelWinner = guide?.DuelWinner ?? "", Raw = raw };
            if (guide != null) result.Against = guide.Against;
            List<Named> mine = null, theirs = null;
            try
            {
                mine = await AbilitiesAsync(version, champion);
                if (opponent != null) theirs = await AbilitiesAsync(version, opponent);
                if (raw != null) result.Setup = (await GameDataAsync(version)).Resolve(raw, mine, source);
            }
            catch (Exception ex) when (SiteCache.IsSiteTrouble(ex)) { Note("Riot's Data Dragon", ex); }
            result.Tip = Tips.Useful(guide?.Tip, champion, opponent, mine, theirs);
            return result;
        }

        private async Task<RawSetup> UGgSetupAsync(Champion champion, string role, string rank)
        {
            var patch = await PatchAsync();
            var file = (await _cache.GetAsync($"ugg overview {patch} {champion.Id}", StatsKeep, async () =>
            {
                var text = await _web.GetAsync(UGgStats.FileUrl("overview", patch, champion.Id), true);
                return await Task.Run(() => UGgStats.TrimOverview(text));
            }, Json.ParseObject)).Value;
            return StatRanks.From(rank).Select(group => UGgStats.ReadOverview(file, group, role)).FirstOrDefault(s => s != null && s.IsComplete);
        }

        // ---- Players ----

        public Task<Profile> GetProfileAsync(Person person) => _opGg.GetProfileAsync(person);

        public async Task<Dictionary<int, Record>> GetPoolAsync(Person person)
        {
            if (RankSites.UGgRegions.TryGetValue(person.Server, out var region))
            {
                try
                {
                    var pool = UGgStats.ReadPool(Json.ParseObject(await _web.PostAsync(UGgStats.Api, UGgStats.PoolQuestion(region, person))));
                    if (pool != null && pool.Count > 0) return pool;
                }
                catch (Exception ex) when (SiteCache.IsSiteTrouble(ex)) { Note("u.gg", ex); }
            }
            return (await _opGg.GetProfileAsync(person))?.Champions;
        }
    }
}
