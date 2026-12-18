using System;
using System.IO;
using System.Linq;
using Xunit;

namespace RiftKey.Tests
{
    public class RankTests : IDisposable
    {
        private readonly TempHome _home = new TempHome();
        public void Dispose() => _home.Dispose();

        private const string Blank = @"{""queueType"":"""",""tier"":"""",""rank"":"""",""lp"":0,""wins"":0,""losses"":0}";

        [Fact]
        public void Reads_u_gg_from_the_newest_season_that_holds_anything()
        {
            var ranks = RankSites.ReadUGg(Json.ParseObject(@"{""data"":{
                ""s26"":{""rankScores"":[{""queueType"":""ranked_solo_5x5"",""tier"":""diamond"",""rank"":""I"",""lp"":75,""wins"":448,""losses"":371}," + Blank + @"]},
                ""s27"":{""rankScores"":[" + Blank + "," + Blank + @"]}}}"));
            Assert.Equal("diamond", ranks.Solo.Tier);
            Assert.Equal(1, ranks.Solo.Division);
            Assert.Equal(75, ranks.Solo.Points);
            Assert.Equal(448, ranks.Solo.Wins);
            Assert.Equal(371, ranks.Solo.Losses);
            Assert.False(ranks.Flex.IsRanked);
            Assert.True(ranks.HasRank);
        }

        [Fact]
        public void A_newer_season_wins_over_an_older_one()
        {
            var ranks = RankSites.ReadUGg(Json.ParseObject(@"{""data"":{
                ""s26"":{""rankScores"":[{""queueType"":""ranked_solo_5x5"",""tier"":""gold"",""rank"":""II"",""lp"":1,""wins"":1,""losses"":1}]},
                ""s27"":{""rankScores"":[{""queueType"":""ranked_flex_sr"",""tier"":""silver"",""rank"":""IV"",""lp"":9,""wins"":3,""losses"":2}]}}}"));
            Assert.False(ranks.Solo.IsRanked);
            Assert.Equal("silver", ranks.Flex.Tier);
            Assert.Equal(4, ranks.Flex.Division);
        }

        [Fact]
        public void U_gg_blanks_mean_unranked_and_a_missing_player_means_unknown()
        {
            var blank = RankSites.ReadUGg(Json.ParseObject(@"{""data"":{""s26"":{""rankScores"":[" + Blank + @"]}}}"));
            Assert.NotNull(blank);
            Assert.False(blank.HasRank);
            Assert.Null(RankSites.ReadUGg(Json.ParseObject(@"{""data"":{""s26"":null},""errors"":[{""message"":""player_info_not_found""}]}")));
            Assert.Throws<FormatException>(() => RankSites.ReadUGg(Json.ParseObject("{}")));
        }

        [Fact]
        public void Reads_dpm_where_a_missing_queue_is_unranked()
        {
            var ranks = RankSites.ReadDpm(Json.ParseObject(@"{""puuid"":""abc"",""ranks"":[
                {""queue"":""RANKED_FLEX_SR"",""tier"":""EMERALD"",""rank"":""III"",""leaguePoints"":12,""wins"":20,""losses"":10}]}"));
            Assert.False(ranks.Solo.IsRanked);
            Assert.Equal("emerald", ranks.Flex.Tier);
            Assert.Equal(3, ranks.Flex.Division);
            Assert.Equal(12, ranks.Flex.Points);
            Assert.Null(RankSites.ReadDpm(Json.ParseObject("{}")));
        }

        [Fact]
        public void Reads_op_gg_with_its_numbered_divisions()
        {
            var ranks = OpGg.ReadRanks(OpGgText.Parse(
                "class LolGetSummonerProfile: data\nclass Data: summoner\nclass Summoner: league_stats\nclass LeagueStat: game_type,tier_info,win,lose\nclass TierInfo: tier,division,lp\n\n" +
                "LolGetSummonerProfile(Data(Summoner([LeagueStat(\"SOLORANKED\",TierInfo(\"MASTER\",1,310),90,70),LeagueStat(\"FLEXRANKED\",TierInfo(null,null,null),null,null)])))"));
            Assert.Equal("master", ranks.Solo.Tier);
            Assert.Equal(310, ranks.Solo.Points);
            Assert.Equal(160, ranks.Solo.Wins + ranks.Solo.Losses);
            Assert.False(ranks.Flex.IsRanked);
        }

        [Fact]
        public void A_tier_no_site_should_send_counts_as_unranked()
        {
            Assert.False(QueueRank.From("<b>gold</b>", 1, 5, 1, 1).IsRanked);
            Assert.False(QueueRank.From(null, 0, 0, 0, 0).IsRanked);
            Assert.Equal(0, QueueRank.From("gold", 1, -5, -1, -1).Points);
        }

        [Fact]
        public void Riot_ids_split_at_the_last_hash_and_need_a_server()
        {
            var who = App.PersonOf(new Account { RiotId = "Hide on bush#KR1", Server = "KR" });
            Assert.Equal("Hide on bush", who.Name);
            Assert.Equal("KR1", who.Tag);
            Assert.Null(App.PersonOf(new Account { RiotId = "", Server = "KR" }));
            Assert.Null(App.PersonOf(new Account { RiotId = "NoTag", Server = "KR" }));
            Assert.Null(App.PersonOf(new Account { RiotId = "Name#", Server = "KR" }));
            Assert.Null(App.PersonOf(new Account { RiotId = "Name#Tag", Server = "" }));
        }

        [Fact]
        public void Ranks_live_in_their_own_file_and_only_count_for_the_same_riot_id()
        {
            var file = Path.Combine(_home.Paths.Local, "ranks.json");
            var account = new Account { Id = "a1", RiotId = "One#NA1", Server = "NA" };
            var book = new RankBook(file, _home.Log);
            Assert.Null(book.For(account));
            book.Set(account, new AccountRanks { Solo = QueueRank.From("gold", 2, 40, 10, 5), Source = "u.gg" }, new DateTime(2026, 12, 18, 1, 2, 3, DateTimeKind.Utc));
            book.Save();

            var again = new RankBook(file, _home.Log);
            var known = again.For(account);
            Assert.Equal("gold", known.Solo.Tier);
            Assert.Equal(2, known.Solo.Division);
            Assert.Equal("u.gg", known.Source);
            Assert.StartsWith("2026-12-18T01:02:03", known.UpdatedAt);
            Assert.False(File.Exists(_home.Paths.DataFile) && File.ReadAllText(_home.Paths.DataFile).Contains("gold"));

            Assert.Null(again.For(new Account { Id = "a1", RiotId = "Other#NA1", Server = "NA" }));
            Assert.Null(again.For(new Account { Id = "a1", RiotId = "One#NA1", Server = "EUW" }));
            again.KeepOnly(Enumerable.Empty<string>());
            Assert.Null(again.For(account));
        }

        [Fact]
        public void A_damaged_ranks_file_is_just_looked_up_again()
        {
            var file = Path.Combine(_home.Paths.Local, "ranks.json");
            File.WriteAllText(file, "{ not json");
            Assert.Null(new RankBook(file, _home.Log).For(new Account { Id = "a1", RiotId = "One#NA1", Server = "NA" }));
        }
    }
}
