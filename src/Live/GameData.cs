using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RiftKey
{
    /// <summary>The names and pictures of runes, summoner spells, items and abilities, from Riot's public Data Dragon files.</summary>
    internal sealed class GameData
    {
        private const string Cdn = Pictures.DataDragon + "cdn/";

        private static readonly Dictionary<int, string[]> ShardNames = new Dictionary<int, string[]>
        {
            [5008] = new[] { "Adaptive Force", "StatModsAdaptiveForceIcon" }, [5005] = new[] { "Attack Speed", "StatModsAttackSpeedIcon" },
            [5007] = new[] { "Ability Haste", "StatModsCDRScalingIcon" }, [5010] = new[] { "Move Speed", "StatModsMovementSpeedIcon" },
            [5001] = new[] { "Health Scaling", "StatModsHealthPlusIcon" }, [5011] = new[] { "Health", "StatModsHealthScalingIcon" },
            [5013] = new[] { "Tenacity and Slow Resist", "StatModsTenacityIcon" }, [5002] = new[] { "Armor", "StatModsArmorIcon" },
            [5003] = new[] { "Magic Resist", "StatModsMagicResIcon" }
        };

        private readonly Dictionary<int, Named> _trees = new Dictionary<int, Named>(), _runes = new Dictionary<int, Named>();
        private readonly Dictionary<int, Named> _spells = new Dictionary<int, Named>(), _items = new Dictionary<int, Named>();
        private readonly Dictionary<int, int[]> _places = new Dictionary<int, int[]>();
        private readonly HashSet<int> _boots = new HashSet<int>();

        public static string RunesUrl(string version) => $"{Cdn}{version}/data/en_US/runesReforged.json";
        public static string SpellsUrl(string version) => $"{Cdn}{version}/data/en_US/summoner.json";
        public static string ItemsUrl(string version) => $"{Cdn}{version}/data/en_US/item.json";
        public static string ChampionUrl(string version, Champion champion) => $"{Cdn}{version}/data/en_US/champion/{champion.File}.json";

        private static string Plain(string name) => Regex.Replace(name ?? "", "<[^>]+>", "").Trim();

        // ---- Riot's files are large, so only what is drawn is kept ----

        public static string Trim(string runes, string spells, string items)
        {
            var trees = (Json.ParseAny(runes) as object[] ?? throw new FormatException("Riot sent no runes")).OfType<Dictionary<string, object>>().Select(t => new
            {
                id = t.Whole("id"), name = t.Text("name"), icon = t.Text("icon"),
                slots = t.Items("slots").Select(s => s.Items("runes").Select(r => new { id = r.Whole("id"), name = r.Text("name"), icon = r.Text("icon") }).ToList()).ToList()
            }).ToList();
            var spellList = (Json.ParseObject(spells).Map("data") ?? throw new FormatException("Riot sent no summoner spells")).Values
                .OfType<Dictionary<string, object>>().Select(s => new { id = int.Parse(s.Text("key")), name = s.Text("name"), icon = s.Map("image").Text("full") }).ToList();
            var itemList = (Json.ParseObject(items).Map("data") ?? throw new FormatException("Riot sent no items"))
                .Where(i => i.Value is Dictionary<string, object> && int.TryParse(i.Key, out _)).Select(i => new
                {
                    id = int.Parse(i.Key), name = Plain(((Dictionary<string, object>)i.Value).Text("name")),
                    boots = ((Dictionary<string, object>)i.Value).List("tags").OfType<string>().Contains("Boots")
                }).ToList();
            return Json.Compact(new { trees, spells = spellList, items = itemList });
        }

        public static GameData Parse(string version, string trimmed)
        {
            var json = Json.ParseObject(trimmed);
            var data = new GameData();
            foreach (var tree in json.Items("trees"))
            {
                data._trees[tree.Whole("id")] = new Named { Id = tree.Whole("id"), Name = tree.Text("name"), Icon = Cdn + "img/" + tree.Text("icon") };
                var slots = tree.List("slots").OfType<object[]>().ToList();
                for (var slot = 0; slot < slots.Count; slot++)
                    foreach (var rune in slots[slot].OfType<Dictionary<string, object>>())
                    {
                        data._runes[rune.Whole("id")] = new Named { Id = rune.Whole("id"), Name = rune.Text("name"), Icon = Cdn + "img/" + rune.Text("icon") };
                        data._places[rune.Whole("id")] = new[] { tree.Whole("id"), slot };
                    }
            }
            foreach (var spell in json.Items("spells"))
                data._spells[spell.Whole("id")] = new Named { Id = spell.Whole("id"), Name = spell.Text("name"), Icon = $"{Cdn}{version}/img/spell/{spell.Text("icon")}" };
            foreach (var item in json.Items("items"))
            {
                data._items[item.Whole("id")] = new Named { Id = item.Whole("id"), Name = item.Text("name"), Icon = $"{Cdn}{version}/img/item/{item.Whole("id")}.png" };
                if (item.Flag("boots")) data._boots.Add(item.Whole("id"));
            }
            if (data._runes.Count == 0 || data._spells.Count == 0 || data._items.Count == 0) throw new FormatException("Riot's game data is missing a part");
            return data;
        }

        public static string TrimAbilities(string version, Champion champion, string text)
        {
            var spells = (Json.ParseObject(text).Map("data")?.Map(champion.File) ?? throw new FormatException("Riot sent no abilities")).Items("spells").Take(4).ToList();
            if (spells.Count < 4) throw new FormatException("Riot sent too few abilities");
            return Json.Compact(spells.Select((s, i) => new { key = "QWER"[i].ToString(), name = s.Text("name"), icon = $"{Cdn}{version}/img/spell/{s.Map("image").Text("full")}" }));
        }

        public static List<Named> ReadAbilities(string trimmed) =>
            (Json.ParseAny(trimmed) as object[] ?? throw new FormatException("No abilities saved")).OfType<Dictionary<string, object>>()
                .Select(a => new Named { Key = a.Text("key"), Name = a.Text("name"), Icon = a.Text("icon") }).ToList();

        private static Named Find(Dictionary<int, Named> from, int id) => from.TryGetValue(id, out var found) ? found : null;

        private static Named Shard(int id) => ShardNames.TryGetValue(id, out var shard)
            ? new Named { Id = id, Name = shard[0], Icon = $"{Cdn}img/perk-images/StatMods/{shard[1]}.png" } : null;

        /// <summary>Puts the numbers the sites send into the order League shows them in. Anything Riot's files do not know is left out.</summary>
        public Setup Resolve(RawSetup raw, IList<Named> abilities, string source)
        {
            List<Named> InTree(int tree) => raw.Perks.Distinct().Where(p => _places.TryGetValue(p, out var place) && place[0] == tree)
                .OrderBy(p => _places[p][1]).Select(p => _runes[p]).ToList();
            var primary = InTree(raw.PrimaryTree);
            var boots = raw.Boots > 0 ? raw.Boots : raw.Core.FirstOrDefault(_boots.Contains);
            return new Setup
            {
                Source = source,
                PrimaryTree = Find(_trees, raw.PrimaryTree), SecondaryTree = Find(_trees, raw.SecondaryTree),
                Keystone = primary.FirstOrDefault(), Primary = primary.Skip(1).ToList(), Secondary = InTree(raw.SecondaryTree),
                Shards = raw.Shards.Select(Shard).Where(s => s != null).ToList(),
                Spells = raw.Spells.Select(s => Find(_spells, s)).Where(s => s != null).ToList(),
                Start = raw.Start.GroupBy(i => i).Select(g => new { Item = Find(_items, g.Key), Count = g.Count() }).Where(i => i.Item != null)
                    .Select(i => new Named { Id = i.Item.Id, Name = i.Item.Name, Icon = i.Item.Icon, Count = i.Count }).ToList(),
                Core = raw.Core.Where(i => i != boots).Select(i => Find(_items, i)).Where(i => i != null).ToList(),
                Boots = Find(_items, boots),
                Skills = raw.Skills.Select(key => abilities?.FirstOrDefault(a => a.Key == key) ?? new Named { Key = key, Name = key }).ToList()
            };
        }
    }
}
