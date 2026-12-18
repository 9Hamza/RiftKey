using System;
using System.Collections.Generic;
using System.Linq;

namespace RiftKey
{
    internal sealed class Suggestion
    {
        public Champion Champion;
        public Standing Standing;
        /// <summary>Against the lane opponent. Null when nobody is known there yet, or the two hardly ever meet.</summary>
        public Record Lane;
        /// <summary>This player's own games on the champion. Null when it is not one they play.</summary>
        public Record Mine;
        /// <summary>Blind picks only: the worst lane it is likely to run into, and its record there.</summary>
        public Champion Hardest;
        public Record HardestRecord;
        public double Score;
        public List<string> Reasons = new List<string>();
    }

    /// <summary>
    /// Ranks champions for one role, in one of two ways. A counter pick looks at the lane opponent first. A blind pick is for
    /// choosing before the opponent shows: it wants a champion with few bad lanes that fits what both teams have so far.
    /// Both lean towards the champions this player really plays. It gives several choices and the player decides.
    /// Scores are in points of win rate.
    /// </summary>
    internal static class PickAdvisor
    {
        private const int MinGames = 500, MinLaneGames = 50;
        // How many games of "just average" every lane record is mixed with, so a lucky small one cannot win
        private const double LanePrior = 200;
        private const double LaneWeight = 1.5, StrengthBesideLane = .3, TierPoint = .4;
        private const double TeamMost = 2, BlindTeamMost = 3, BlindTeamWeight = 1.5;
        private const double KnownMost = 2, KnownFully = 30, MineMost = 1.5, MinePrior = 10, MinMineGames = 5;
        private const double RoleShare = .03;
        // Blind picks: an opponent picked this often counts as one the player is likely to meet
        private const double CommonPick = .02, RiskWeight = 1.5, SafeRisk = .35;
        // A blind pick has to be a usual pick for the role, and "few bad lanes" is only said when no common lane is truly bad
        private const double UsualPick = .01, FairLane = .46;

        public static List<Suggestion> Suggest(Draft draft, string role, Champion opponent, Dictionary<int, Record> opponentAgainst, HashSet<int> pickable,
            Dictionary<string, List<Standing>> standings, Champions champions, Dictionary<int, Record> pool, int count, bool isBlind = false)
        {
            var enemies = draft.Enemies.Select(s => champions.Find(s.Champion)).Where(c => c != null).ToList();
            var allies = draft.Allies.Select(s => champions.Find(s.Champion)).Where(c => c != null).ToList();
            var field = standings[role];
            var isNicheKnown = isBlind && field.Any(s => s.PickRate > 0);
            return field
                .Where(s => !isNicheKnown || s.PickRate >= UsualPick)
                .Where(s => s.Games >= MinGames && s.RoleRate >= RoleShare && !draft.Taken.Contains(s.Champion) && pickable?.Contains(s.Champion) != false)
                .Select(s =>
                {
                    var pick = new Suggestion { Champion = champions.Find(s.Champion), Standing = s };
                    if (isBlind) RateBlind(pick, field, draft.Taken, champions);
                    else RateCounter(pick, opponent, opponentAgainst);
                    var fit = FitTeams(pick.Champion, enemies, allies, pick.Reasons);
                    pick.Score += isBlind ? Clamp(fit * BlindTeamWeight, BlindTeamMost) : Clamp(fit, TeamMost);
                    RateMine(pick, pool);
                    return pick;
                })
                .OrderByDescending(s => s.Score).ThenByDescending(s => s.Standing.Games)
                .Take(count).ToList();
        }

        private static double Strength(Standing standing) => (standing.WinRate - .5) * 100 + (3 - standing.Tier) * TierPoint;

        private static void RateCounter(Suggestion pick, Champion opponent, Dictionary<int, Record> opponentAgainst)
        {
            var standing = pick.Standing;
            if (opponent == null || opponentAgainst == null)
            {
                pick.Score = Strength(standing);
                return;
            }
            // The record is the opponent's, so their losses are this champion's wins
            opponentAgainst.TryGetValue(pick.Champion.Id, out var theirs);
            var games = theirs?.Games ?? 0;
            var wins = games - (theirs?.Wins ?? 0);
            var rate = (wins + LanePrior * standing.WinRate) / (games + LanePrior);
            pick.Score = (rate - .5) * 100 * LaneWeight + Strength(standing) * StrengthBesideLane;
            if (games >= MinLaneGames) pick.Lane = new Record { Games = games, Wins = wins };
        }

        /// <summary>
        /// How strong the champion is, less what it stands to lose in the lanes it does badly in. Each bad lane counts by
        /// how often that opponent is picked, and one that is banned or already taken cannot happen at all.
        /// </summary>
        private static void RateBlind(Suggestion pick, List<Standing> field, HashSet<int> taken, Champions champions)
        {
            var standing = pick.Standing;
            var risk = 0.0;
            var hardestRate = 1.0;
            foreach (var bad in standing.Worst.Where(w => !taken.Contains(w.Key) && w.Value.Games >= MinLaneGames))
            {
                var share = field.FirstOrDefault(s => s.Champion == bad.Key)?.PickRate ?? 0;
                var rate = (bad.Value.Wins + LanePrior * standing.WinRate) / (bad.Value.Games + LanePrior);
                risk += share * Math.Max(0, .5 - rate) * 100;
                if (share < CommonPick || rate >= hardestRate || champions.Find(bad.Key) == null) continue;
                hardestRate = rate;
                pick.Hardest = champions.Find(bad.Key);
                pick.HardestRecord = bad.Value;
            }
            pick.Score = Strength(standing) - risk * RiskWeight;
            if (standing.Worst.Count > 0 && risk <= SafeRisk && hardestRate >= FairLane) pick.Reasons.Add("Few bad lanes");
        }

        /// <summary>The player's own champions come first: a little for knowing it, more for winning on it.</summary>
        private static void RateMine(Suggestion pick, Dictionary<int, Record> pool)
        {
            if (pool == null || !pool.TryGetValue(pick.Champion.Id, out var record) || record.Games < MinMineGames) return;
            pick.Mine = record;
            var rate = (record.Wins + MinePrior / 2) / (record.Games + MinePrior);
            pick.Score += KnownMost * Math.Min(1, record.Games / KnownFully) + Clamp((rate - .5) * 10, MineMost);
        }

        private static double Clamp(double value, double most) => Math.Max(-most, Math.Min(most, value));

        /// <summary>Plain rules of thumb from what kind of champions are on each side. Worth much less than the lane on purpose.</summary>
        private static double FitTeams(Champion pick, List<Champion> enemies, List<Champion> allies, List<string> reasons)
        {
            var score = 0.0;
            void Good(double points, string reason) { score += points; reasons.Add(reason); }
            var isSturdy = pick.Is("Tank") || pick.Is("Fighter");
            var physical = enemies.Count(e => !e.IsMagic);
            var magic = enemies.Count - physical;

            if (enemies.Count(e => e.Is("Tank")) >= 2)
            {
                if (pick.Is("Marksman") || (pick.Is("Fighter") && !pick.Is("Mage"))) Good(1, "Can wear down their tanks");
                else if (pick.Is("Assassin")) score -= 1;
            }
            if (enemies.Count(e => e.Is("Assassin")) >= 2)
            {
                if (isSturdy) Good(.8, "Hard for their assassins to kill");
                else if (!pick.Is("Assassin")) score -= .6;
            }
            if (enemies.Count(e => e.IsFragile) >= 3 && pick.Is("Assassin")) Good(1, "Their team is easy to burst");
            if (pick.Is("Tank") && enemies.Count >= 3)
            {
                if (magic <= 1 && physical >= 3) Good(.6, "Armor works against most of their team");
                if (physical <= 1 && magic >= 3) Good(.6, "Magic resist works against most of their team");
            }
            if (allies.Count >= 3)
            {
                if (pick.IsMagic && allies.All(a => !a.IsMagic)) Good(1, "Adds the magic damage your team lacks");
                if (!pick.IsMagic && allies.All(a => a.IsMagic)) Good(1, "Adds the physical damage your team lacks");
                if (pick.Is("Tank") && !allies.Any(a => a.Is("Tank"))) Good(.6, "Gives your team a front line");
            }
            return score;
        }
    }
}
