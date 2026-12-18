using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RiftKey
{
    /// <summary>
    /// Decides whether a matchup tip is worth showing. Most tips say what every player already knows about the
    /// opponent. One is kept only when it is about this exact pair: it has to name an ability, and it has to
    /// say what this player's own champion does about it.
    /// </summary>
    internal static class Tips
    {
        private const int ShortestUseful = 40;
        private static readonly Regex AbilityKey = new Regex(@"[\[(]\s*(?:[QWER]|Passive)\s*[\])]", RegexOptions.Compiled);

        /// <summary>The tip, or nothing. The ability lists may be null while they are still being looked up.</summary>
        public static string Useful(string tip, Champion mine, Champion opponent, IEnumerable<Named> myAbilities, IEnumerable<Named> theirAbilities)
        {
            tip = (tip ?? "").Trim();
            if (tip.Length < ShortestUseful || mine == null || opponent == null) return "";
            bool Says(string words) => words.Length > 2 && tip.IndexOf(words, StringComparison.OrdinalIgnoreCase) >= 0;
            bool Names(IEnumerable<Named> abilities) => abilities != null && abilities.Any(a => Says(a.Name));

            var namesAnAbility = AbilityKey.IsMatch(tip) || Names(myAbilities) || Names(theirAbilities);
            var isAboutMine = Says(mine.Name) || Names(myAbilities);
            return namesAnAbility && isAboutMine ? tip : "";
        }
    }
}
