using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace RiftKey.Tests
{
    /// <summary>Reading the stats sites, mixing what they say, and keeping the last known numbers.</summary>
    public class StatsTests : IDisposable
    {
        private const int Ahri = 103, Zed = 238, Galio = 3;
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "riftkey-stats-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        private static readonly Champions All = Champions.Parse("16.24.1", Json.ParseObject(
            @"{""data"":{""Ahri"":{""id"":""Ahri"",""key"":""103"",""name"":""Ahri"",""tags"":[""Mage""],""info"":{""attack"":3,""magic"":8}},
               ""Zed"":{""id"":""Zed"",""key"":""238"",""name"":""Zed"",""tags"":[""Assassin""],""info"":{""attack"":9,""magic"":1}},
               ""MonkeyKing"":{""id"":""MonkeyKing"",""key"":""62"",""name"":""Wukong"",""tags"":[""Fighter""],""info"":{""attack"":8,""magic"":2}}}}"));

        // ---- Rank groups ----

        [Fact]
        public void A_players_rank_picks_the_group_of_ranks_and_wider_ones_behind_it()
        {
            Assert.Equal(new[] { "gold", "overall" }, StatRanks.Ladder("GOLD"));
            Assert.Equal(new[] { "diamond", "diamond_plus", "emerald_plus", "platinum_plus", "overall" }, StatRanks.Ladder("diamond"));
            Assert.Equal("master_plus", StatRanks.Ladder("CHALLENGER")[0]);
            Assert.Equal("emerald_plus", StatRanks.Ladder("")[0]); // unranked starts where the sites do
            Assert.Equal("emerald_plus", StatRanks.Ladder("nonsense")[0]);
            Assert.Equal(("Diamond", "Master and above", "all ranks"), (StatRanks.Label("diamond"), StatRanks.Label("master_plus"), StatRanks.Label("overall")));
            Assert.Equal(("3", "all"), (StatRanks.UGg("diamond"), StatRanks.Lolalytics("overall")));
        }

        // ---- u.gg ----

        private const string Ranking = @"[{""top"":[],""jungle"":[],""adc"":[],
            ""mid"":[[""103"",[[238,60,100],[3,0,0]],520,1000,0,0],[""238"",[],480,1000,0,0]],
            ""supp"":[[""103"",[],10,50,0,0]]},{""total_matches"":10000},""2026-12-17"",1.0]";

        [Fact]
        public void Reads_every_champion_in_every_role_from_u_gg()
        {
            var mid = UGgStats.ReadStandings(Ranking)["mid"];
            var ahri = mid.Single(s => s.Champion == Ahri);
            Assert.Equal((1000, .52), (ahri.Games, ahri.WinRate));
            Assert.Equal(1000.0 / 1050, ahri.RoleRate, 6);
            Assert.Equal(.1, ahri.PickRate, 6);
            // The file counts the opponent's wins, so 60 of 100 for Zed is 40 for Ahri
            Assert.Equal((100, 40), (ahri.Worst[Zed].Games, ahri.Worst[Zed].Wins));
            Assert.False(ahri.Worst.ContainsKey(Galio)); // no games, no record
            Assert.True(ahri.Tier < mid.Single(s => s.Champion == Zed).Tier);
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("[]")]
        [InlineData(@"[{""mid"":[]}, {}]")]
        [InlineData("not json")]
        public void A_changed_u_gg_file_is_noticed_not_guessed_at(string text) =>
            Assert.True(SiteCache.IsSiteTrouble(Xunit.Record.Exception(() => UGgStats.ReadStandings(text))));

        [Fact]
        public void Keeps_the_worldwide_matchups_and_turns_them_to_the_champions_side()
        {
            const string file = @"{""12"":{""3"":{""5"":[[[238,60,100,7,7,7],[3,300,1000,0,0]],""ts""]},""11"":{""5"":[[[238,3000,6000,0,0]],""ts""]}},""1"":{""3"":{""5"":[[[238,1,1]],""ts""]}}}";
            var trimmed = UGgStats.TrimMatchups(file);
            Assert.DoesNotContain("ts", trimmed);
            var saved = Json.ParseObject(trimmed);
            var diamond = UGgStats.ReadMatchups(saved, "diamond", "mid");
            Assert.Equal((100, 40), (diamond[Zed].Games, diamond[Zed].Wins));
            Assert.Equal((1000, 700), (diamond[Galio].Games, diamond[Galio].Wins));
            Assert.Equal(6000, UGgStats.ReadMatchups(saved, "diamond_plus", "mid")[Zed].Games);
            Assert.Empty(UGgStats.ReadMatchups(saved, "diamond", "top"));
            Assert.Empty(UGgStats.ReadMatchups(saved, "iron", "mid"));
        }

        private const string Overview = @"{""12"":{""17"":{""5"":[[[10,5,8100,8200,[8106,8112,8226,8140,8139,8210]],[10,5,[4,14]],[10,5,[1056,2003,2003]],
            [10,5,[3118,3020,3100]],[10,5,[""W"",""Q""],""QWE""],[],[5,10],false,[10,5,[""5005"",""5008"",""5001""]]],""ts""]}}}";

        [Fact]
        public void Reads_what_most_players_bring_from_u_gg()
        {
            var saved = Json.ParseObject(UGgStats.TrimOverview(Overview));
            var setup = UGgStats.ReadOverview(saved, "emerald_plus", "mid");
            Assert.True(setup.IsComplete);
            Assert.Equal((8100, 8200), (setup.PrimaryTree, setup.SecondaryTree));
            Assert.Equal(new[] { 4, 14 }, setup.Spells);
            Assert.Equal(new[] { 5005, 5008, 5001 }, setup.Shards);
            Assert.Equal(new[] { "Q", "W", "E" }, setup.Skills);
            Assert.Null(UGgStats.ReadOverview(saved, "emerald_plus", "top"));
            Assert.Null(UGgStats.ReadOverview(saved, "iron", "mid"));
        }

        [Fact]
        public void Reads_the_champions_a_player_really_plays()
        {
            var pool = UGgStats.ReadPool(Json.ParseObject(@"{""data"":{""s26"":[{""basicChampionPerformances"":[{""championId"":103,""totalMatches"":40,""wins"":25},
                {""championId"":238,""totalMatches"":0,""wins"":0}]}],""s27"":null,""s28"":[]}}"));
            Assert.Equal((40, 25), (pool[Ahri].Games, pool[Ahri].Wins));
            Assert.False(pool.ContainsKey(Zed));
            Assert.Null(UGgStats.ReadPool(Json.ParseObject(@"{""errors"":[{""message"":""player_info_not_found""}]}")));
            Assert.Empty(UGgStats.ReadPool(Json.ParseObject(@"{""data"":{""s26"":[]}}")));
            Assert.Throws<FormatException>(() => UGgStats.ReadPool(Json.ParseObject("{}")));
        }

        [Fact]
        public void The_pool_question_carries_the_name_only_as_a_variable()
        {
            var question = Json.Compact(UGgStats.PoolQuestion("euw1", new Person { Name = "Some One", Tag = "EUW", Server = "EUW" }));
            Assert.Contains("fetchPlayerStatistics", question);
            Assert.Equal(1, question.Split(new[] { "Some One" }, StringSplitOptions.None).Length - 1);
        }

        // ---- Lolalytics ----

        [Fact]
        public void Lolalytics_win_rates_lose_the_lift_that_site_adds()
        {
            var rows = Lolalytics.ReadCounters(@"{""stats"":{""avgWr"":52},""counters"":[{""cid"":238,""vsWr"":54,""n"":1000},{""cid"":3,""vsWr"":48.5,""n"":0}]}");
            Assert.Equal((1000, 520), (rows[Zed].Games, rows[Zed].Wins));
            Assert.False(rows.ContainsKey(Galio));
            Assert.Throws<FormatException>(() => Lolalytics.ReadCounters("{}"));
        }

        [Fact]
        public void Lolalytics_is_asked_by_its_own_names()
        {
            var url = Lolalytics.CounterUrl("16.24", All.Find(62), "adc", "overall");
            Assert.Contains("c=wukong", url);
            Assert.Contains("lane=bottom", url);
            Assert.Contains("tier=all", url);
        }

        // ---- Mixing the sites ----

        private static KeyValuePair<Dictionary<int, Record>, double> Site(double weight, params (int Champion, int Games, int Wins)[] rows) =>
            new KeyValuePair<Dictionary<int, Record>, double>(rows.ToDictionary(r => r.Champion, r => new Record { Games = r.Games, Wins = r.Wins }), weight);

        [Fact]
        public void Sites_are_averaged_by_how_many_games_each_saw()
        {
            var mixed = Combined.Blend(new[] { Site(1, (Zed, 1000, 500)), Site(1, (Zed, 500, 300)), Site(.5, (Zed, 2000, 1200), (Galio, 400, 100)) });
            // 500 + 300 + half of 1200 wins over 1000 + 500 + half of 2000 games is 56%, shown at the size of the largest count
            Assert.Equal((2000, 1120), (mixed[Zed].Games, mixed[Zed].Wins));
            Assert.Equal((400, 100), (mixed[Galio].Games, mixed[Galio].Wins)); // one site alone still counts
        }

        [Fact]
        public void A_handful_of_games_on_one_site_does_not_move_the_others()
        {
            var mixed = Combined.Blend(new[] { Site(1, (Zed, 1000, 500)), Site(1, (Zed, 10, 10)) });
            Assert.Equal((1000, 500), (mixed[Zed].Games, mixed[Zed].Wins));
            Assert.Equal(10, Combined.Blend(new[] { Site(1, (Zed, 10, 10)) })[Zed].Games); // unless it is all there is
        }

        // ---- Keeping what the sites said ----

        [Fact]
        public async Task A_site_is_asked_once_and_its_last_answer_shows_when_it_is_down()
        {
            var now = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            var cache = new SiteCache(_folder, () => now);
            var asked = 0;
            var isDown = false;
            Task<string> Load() { asked++; return isDown ? Task.FromException<string>(new HttpRequestException("down")) : Task.FromResult("42"); }
            Task<Cached<int>> Get() => cache.GetAsync("u.gg ranking 16_24 diamond", TimeSpan.FromHours(24), Load, int.Parse);

            Assert.Equal((42, false), ((await Get()).Value, (await Get()).IsStale));
            Assert.Equal(1, asked);
            now = now.AddHours(25);
            isDown = true;
            var late = await Get();
            Assert.Equal((42, true), (late.Value, late.IsStale));
            Assert.Equal(2, asked);
        }

        [Fact]
        public async Task A_site_that_changed_cannot_wipe_out_good_numbers()
        {
            var now = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            var cache = new SiteCache(_folder, () => now);
            var answer = "42";
            Task<Cached<int>> Get() => cache.GetAsync("key", TimeSpan.FromHours(1), () => Task.FromResult(answer), int.Parse);
            await Get();
            now = now.AddHours(2);
            answer = "<html>a new page</html>";
            Assert.Equal((42, true), ((await Get()).Value, (await Get()).IsStale));
            answer = "43";
            Assert.Equal((43, false), ((await Get()).Value, (await Get()).IsStale));
        }

        [Fact]
        public async Task With_nothing_saved_the_trouble_is_passed_on_and_clearing_forgets()
        {
            var cache = new SiteCache(_folder);
            await Assert.ThrowsAsync<HttpRequestException>(() => cache.GetAsync("key", TimeSpan.FromHours(1), () => Task.FromException<string>(new HttpRequestException("down")), int.Parse));
            await cache.GetAsync("key", TimeSpan.FromHours(1), () => Task.FromResult("1"), int.Parse);
            Assert.Single(Directory.GetFiles(_folder));
            cache.Clear();
            Assert.Empty(Directory.GetFiles(_folder));
        }

        [Fact]
        public async Task Saved_files_are_named_plainly_and_stay_in_their_folder()
        {
            var cache = new SiteCache(_folder);
            await cache.GetAsync(@"..\..\evil key/16.24", TimeSpan.FromHours(1), () => Task.FromResult("1"), int.Parse);
            Assert.Equal(".._.._evil_key_16.24.json", Path.GetFileName(Directory.GetFiles(_folder).Single()));
        }

        // ---- Tips ----

        private static readonly List<Named> AhriKit = new List<Named> { new Named { Key = "Q", Name = "Orb of Deception" }, new Named { Key = "E", Name = "Charm" } };
        private static readonly List<Named> ZedKit = new List<Named> { new Named { Key = "W", Name = "Living Shadow" }, new Named { Key = "R", Name = "Death Mark" } };

        [Theory]
        [InlineData("Do not use Charm [E] until Zed closes in using Living Shadow (W).", true)]
        [InlineData("Ahri can dodge Death Mark by saving her ultimate for the moment he reappears.", true)]
        [InlineData("Zed is weak early. Ward the river and play safe until your jungler comes.", false)] // what everyone knows
        [InlineData("Dodge his Razor Shuriken (Q) and he has nothing left to trade with.", false)] // about him, not about this pair
        [InlineData("Stay behind your minions.", false)]
        [InlineData("", false)]
        public void Only_a_tip_about_this_exact_pair_is_shown(string tip, bool isShown) =>
            Assert.Equal(isShown ? tip : "", Tips.Useful(tip, All.Find(Ahri), All.Find(Zed), AhriKit, ZedKit));

        [Fact]
        public void A_tip_waits_for_nothing_it_cannot_check()
        {
            Assert.Equal("", Tips.Useful("Do not use Charm until he has used Living Shadow.", All.Find(Ahri), All.Find(Zed), null, null));
            Assert.Equal("", Tips.Useful("Do not use Charm [E] until Zed closes in.", All.Find(Ahri), null, AhriKit, null));
        }

        // ---- Names and pictures ----

        private const string Runes = @"[{""id"":8100,""icon"":""perk-images/Styles/7200_Domination.png"",""name"":""Domination"",""slots"":[
            {""runes"":[{""id"":8112,""icon"":""perk-images/Styles/Domination/Electrocute/Electrocute.png"",""name"":""Electrocute""}]},
            {""runes"":[{""id"":8139,""icon"":""a.png"",""name"":""Taste of Blood""}]},{""runes"":[{""id"":8140,""icon"":""b.png"",""name"":""Grisly Mementos""}]},
            {""runes"":[{""id"":8106,""icon"":""c.png"",""name"":""Ultimate Hunter""}]}]},
            {""id"":8200,""icon"":""s.png"",""name"":""Sorcery"",""slots"":[{""runes"":[]},{""runes"":[{""id"":8226,""icon"":""d.png"",""name"":""Manaflow Band""}]},
            {""runes"":[{""id"":8210,""icon"":""e.png"",""name"":""Transcendence""}]}]}]";
        private const string Spells = @"{""data"":{""SummonerFlash"":{""key"":""4"",""name"":""Flash"",""image"":{""full"":""SummonerFlash.png""}},
            ""SummonerDot"":{""key"":""14"",""name"":""Ignite"",""image"":{""full"":""SummonerDot.png""}}}}";
        private const string Items = @"{""data"":{""1056"":{""name"":""Doran's Ring"",""tags"":[""Mana""]},""2003"":{""name"":""Health Potion"",""tags"":[]},
            ""3020"":{""name"":""Sorcerer's Shoes"",""tags"":[""Boots""]},""3118"":{""name"":""<b>Malignance</b>"",""tags"":[]},""3100"":{""name"":""Lich Bane"",""tags"":[]}}}";

        private static GameData Data() => GameData.Parse("16.24.1", GameData.Trim(Runes, Spells, Items));

        [Fact]
        public void A_setup_is_laid_out_the_way_League_shows_it()
        {
            var raw = UGgStats.ReadOverview(Json.ParseObject(UGgStats.TrimOverview(Overview)), "emerald_plus", "mid");
            var setup = Data().Resolve(raw, AhriKit, "u.gg");
            Assert.Equal(("Domination", "Electrocute", "Sorcery"), (setup.PrimaryTree.Name, setup.Keystone.Name, setup.SecondaryTree.Name));
            Assert.Equal(new[] { "Taste of Blood", "Grisly Mementos", "Ultimate Hunter" }, setup.Primary.Select(r => r.Name));
            Assert.Equal(new[] { "Manaflow Band", "Transcendence" }, setup.Secondary.Select(r => r.Name));
            Assert.Equal(new[] { "Attack Speed", "Adaptive Force", "Health Scaling" }, setup.Shards.Select(r => r.Name));
            Assert.Equal(new[] { "Flash", "Ignite" }, setup.Spells.Select(r => r.Name));
            Assert.Equal(new[] { ("Doran's Ring", 1), ("Health Potion", 2) }, setup.Start.Select(i => (i.Name, i.Count)));
            Assert.Equal(new[] { "Malignance", "Lich Bane" }, setup.Core.Select(i => i.Name)); // the boots are shown on their own
            Assert.Equal("Sorcerer's Shoes", setup.Boots.Name);
            Assert.Equal(new[] { "Orb of Deception", "W", "Charm" }, setup.Skills.Select(s => s.Name)); // an ability without a name still shows its key
        }

        [Fact]
        public void Every_picture_comes_from_Riots_own_servers()
        {
            var raw = UGgStats.ReadOverview(Json.ParseObject(UGgStats.TrimOverview(Overview)), "emerald_plus", "mid");
            var setup = Data().Resolve(raw, null, "u.gg");
            var pictures = new[] { setup.PrimaryTree, setup.SecondaryTree, setup.Keystone, setup.Boots }
                .Concat(setup.Primary).Concat(setup.Secondary).Concat(setup.Shards).Concat(setup.Spells).Concat(setup.Start).Concat(setup.Core).ToList();
            Assert.Equal(18, pictures.Count);
            Assert.All(pictures, p => Assert.True(Pictures.IsAllowed(p.Icon), p.Icon));
        }

        [Fact]
        public void Abilities_keep_their_keys()
        {
            const string champion = @"{""data"":{""Ahri"":{""spells"":[{""name"":""Orb of Deception"",""image"":{""full"":""AhriQ.png""}},{""name"":""Fox Fire"",""image"":{""full"":""AhriW.png""}},
                {""name"":""Charm"",""image"":{""full"":""AhriE.png""}},{""name"":""Spirit Rush"",""image"":{""full"":""AhriR.png""}}]}}}";
            var kit = GameData.ReadAbilities(GameData.TrimAbilities("16.24.1", All.Find(Ahri), champion));
            Assert.Equal(new[] { ("Q", "Orb of Deception"), ("W", "Fox Fire"), ("E", "Charm"), ("R", "Spirit Rush") }, kit.Select(a => (a.Key, a.Name)));
            Assert.True(Pictures.IsAllowed(kit[0].Icon));
            Assert.Throws<FormatException>(() => GameData.TrimAbilities("16.24.1", All.Find(Zed), champion));
        }

        // ---- OP.GG's matchup guide ----

        [Fact]
        public void Reads_the_exact_matchup_setup_from_OP_GG()
        {
            var m = OpGg.ReadMatchup(Json.ParseObject(@"{""data"":{""lane_advantage_champion"":""Zed"",
                ""runes"":[{""primary_page_id"":8100,""primary_rune_ids"":[8112,8139,8140,8106],""secondary_page_id"":8200,""secondary_rune_ids"":[8210,8226],""stat_mod_ids"":[5005,5008,5001]}],
                ""summoner_spells"":[{""ids"":[4,14]},{""ids"":[4,12]}],""starter_items"":[{""ids"":[1056,2003,2003]}],""core_items"":[{""ids"":[3118,3100]}],
                ""boots"":[{""ids"":[3020]}],""skill_masteries"":[{""ids"":[""Q"",""W"",""E""]}],
                ""counters"":[{""champion_id"":238,""play"":100,""win"":45}]}}"));
            Assert.True(m.Raw.IsComplete);
            Assert.Equal((8100, 6, 3020), (m.Raw.PrimaryTree, m.Raw.Perks.Length, m.Raw.Boots));
            Assert.Equal(new[] { 4, 14 }, m.Raw.Spells);
            Assert.Equal(45, m.Against[Zed].Wins);
            var setup = Data().Resolve(m.Raw, null, "OP.GG");
            Assert.Equal(("Electrocute", "Sorcerer's Shoes"), (setup.Keystone.Name, setup.Boots.Name));
            Assert.Equal(new[] { "Malignance", "Lich Bane" }, setup.Core.Select(i => i.Name));
        }

        [Fact]
        public void A_guide_with_nothing_in_it_is_not_a_setup() =>
            Assert.False(OpGg.ReadMatchup(Json.ParseObject(@"{""data"":{}}")).Raw.IsComplete);
    }
}
