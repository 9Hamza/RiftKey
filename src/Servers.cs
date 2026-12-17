using System;
using System.Collections.Generic;
using System.Linq;

namespace RiftKey
{
    internal static class Servers
    {
        public const string Default = "NA";

        private static readonly (string Prefix, string Code)[] Regions =
        {
            ("na", "NA"), ("euw", "EUW"), ("eun", "EUNE"), ("kr", "KR"), ("br", "BR"),
            ("la1", "LAN"), ("lan", "LAN"), ("la2", "LAS"), ("las", "LAS"), ("oc", "OCE"),
            ("tr", "TR"), ("ru", "RU"), ("jp", "JP"), ("me", "ME"),
            ("sg", "SEA"), ("sea", "SEA"), ("ph", "SEA"), ("th", "SEA"), ("tw", "TW"), ("vn", "VN")
        };

        public static readonly IReadOnlyList<string> Codes = Regions.Select(r => r.Code).Distinct().ToList();

        /// <summary>Turns what the Riot Client reports, like na1 or euw1, into a server code. Null if unknown.</summary>
        public static string FromRegion(string region) =>
            string.IsNullOrEmpty(region) ? null
                : Regions.FirstOrDefault(r => region.StartsWith(r.Prefix, StringComparison.OrdinalIgnoreCase)).Code;
    }
}
