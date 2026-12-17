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
        public Record Mine;
        public double Score;
        public List<string> Reasons = new List<string>();
    }

    /// <summary>
    /// Ranks champions for one role. The lane opponent counts most, then how the champion fits against the rest of the
    /// enemy team, then how well this player knows it. It gives several choices and the player decides.
    /// Scores are in points of win rate.
    /// </summary>
    internal static class PickAdvisor
    {
        private const int MinGames = 500, MinLaneGames = 50;
        // How many games of "just average" every lane record is mixed with, so a lucky small one cannot win
        private const double LanePrior = 200;
        private const double LaneWeight = 1.5, StrengthBesideLane = .3, TierPoint = .4;
        private const double TeamMost = 2, KnownMost = 1, KnownFully = 30, MineMost = 1.5, MinePrior = 10, MinMineGames = 5;
        private const double RoleShare = .03;

        public static List<Suggestion> Suggest(Draft draft, string role, Champion opponent, Matchup opponentLane, HashSet<int> pickable,
            Dictionary<string, List<Standing>> standings, Champions champions, Profile mine, int count)
        {
            var enemies = draft.Enemies.Select(s => champions.Find(s.Champion)).Where(c => c != null).ToList();
            var allies = draft.Allies.Select(s => champions.Find(s.Champion)).Where(c => c != null).ToList();
            return standings[role]
                .Where(s => s.Games >= MinGames && s.RoleRate >= RoleShare && !draft.Taken.Contains(s.Champion) && pickable?.Contains(s.Champion) != false)
                .Select(s => Rate(s, champions.Find(s.Champion), opponent, opponentLane, enemies, allies, mine))
                .OrderByDescending(s => s.Score).ThenByDescending(s => s.Standing.Games)
                .Take(count).ToList();
        }

        private static Suggestion Rate(Standing standing, Champion champion, Champion opponent, Matchup opponentLane,
            List<Champion> enemies, List<Champion> allies, Profile mine)
        {
            var pick = new Suggestion { Champion = champion, Standing = standing };
            var strength = (standing.WinRate - .5) * 100 + (3 - standing.Tier) * TierPoint;
            if (opponent == null || opponentLane == null) pick.Score = strength;
            else
            {
                // The record is the opponent's, so their losses are this champion's wins
                opponentLane.Against.TryGetValue(champion.Id, out var theirs);
                var games = theirs?.Games ?? 0;
                var wins = games - (theirs?.Wins ?? 0);
                var rate = (wins + LanePrior * standing.WinRate) / (games + LanePrior);
                pick.Score = (rate - .5) * 100 * LaneWeight + strength * StrengthBesideLane;
                if (games >= MinLaneGames) pick.Lane = new Record { Games = games, Wins = wins };
            }
            pick.Score += Clamp(FitTeams(champion, enemies, allies, pick.Reasons), TeamMost);
            if (mine != null && mine.Champions.TryGetValue(champion.Id, out var record) && record.Games >= MinMineGames)
            {
                pick.Mine = record;
                var rate = (record.Wins + MinePrior / 2) / (record.Games + MinePrior);
                pick.Score += KnownMost * Math.Min(1, record.Games / KnownFully) + Clamp((rate - .5) * 10, MineMost);
            }
            return pick;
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
