using System;

namespace RiftKey
{
    /// <summary>The only places the page may load a picture from: Riot's own image servers.</summary>
    internal static class Pictures
    {
        public const string DataDragon = "https://ddragon.leagueoflegends.com/";
        public const string CommunityDragon = "https://raw.communitydragon.org/";

        public static bool IsAllowed(string url) =>
            (url.StartsWith(DataDragon + "cdn/", StringComparison.Ordinal) || url.StartsWith(CommunityDragon + "latest/", StringComparison.Ordinal))
            && url.EndsWith(".png", StringComparison.Ordinal) && url.IndexOf("..", StringComparison.Ordinal) < 0;
    }
}
