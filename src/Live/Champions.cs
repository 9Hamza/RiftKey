using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RiftKey
{
    internal sealed class Champion
    {
        public int Id;
        public string Name, File;
        public string[] Kinds = new string[0];
        public bool IsMagic;

        public bool Is(string kind) => Kinds.Contains(kind);
        /// <summary>Easy to kill once reached.</summary>
        public bool IsFragile => !Is("Tank") && !Is("Fighter") && (Is("Mage") || Is("Marksman") || Is("Support"));
        /// <summary>How OP.GG wants the name in a question: XIN_ZHAO, VELKOZ, NUNU_WILLUMP.</summary>
        public string Question => Regex.Replace(Name.ToUpperInvariant().Replace("'", "").Replace(".", ""), "[^A-Z0-9]+", "_").Trim('_');
    }

    /// <summary>Every champion in the current patch, from Riot's public Data Dragon files.</summary>
    internal sealed class Champions
    {
        private readonly Dictionary<int, Champion> _byId;
        private readonly Dictionary<string, Champion> _byName = new Dictionary<string, Champion>();

        public string Version { get; }

        private Champions(string version, List<Champion> all)
        {
            Version = version;
            _byId = all.ToDictionary(c => c.Id);
            foreach (var c in all) _byName[Plain(c.File)] = _byName[Plain(c.Name)] = c;
        }

        public static Champions Parse(string version, Dictionary<string, object> json)
        {
            var entries = json.Map("data") ?? throw new FormatException("Riot sent no champions");
            return new Champions(version, entries.Values.OfType<Dictionary<string, object>>().Select(Read).ToList());
        }

        private static Champion Read(Dictionary<string, object> entry)
        {
            var info = entry.Map("info");
            return new Champion
            {
                Id = int.Parse(entry.Text("key")), Name = entry.Text("name"), File = entry.Text("id"),
                Kinds = entry.List("tags").OfType<string>().ToArray(), IsMagic = info.Number("magic") > info.Number("attack")
            };
        }

        private static string Plain(string name) => new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        public Champion Find(int id) => _byId.TryGetValue(id, out var c) ? c : null;
        public Champion Find(string name) => _byName.TryGetValue(Plain(name ?? ""), out var c) ? c : null;
    }
}
