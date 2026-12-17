using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RiftKey
{
    internal sealed class Person
    {
        public string Name = "", Tag = "", Server = "";
        public string Key => $"{Name}#{Tag}@{Server}".ToUpperInvariant();
        public bool IsKnown => Name.Length > 0 && Tag.Length > 0 && Server.Length > 0;
    }

    /// <summary>What League on this PC says about itself. It only ever reads, it never acts for the player.</summary>
    internal interface ILeagueClient
    {
        /// <summary>League's own word for what is going on, like Lobby, ChampSelect or InProgress. Empty when closed, null when it was too busy to answer.</summary>
        Task<string> GetPhaseAsync();
        Task<Dictionary<string, object>> GetChampSelectAsync();
        /// <summary>The champions this player may pick, or null when League did not say.</summary>
        Task<HashSet<int>> GetPickableAsync();
        /// <summary>Name, tag and server of the player in League. Null when League did not say.</summary>
        Task<Person> GetMeAsync();
        /// <summary>What the running game shows on its scoreboard. Null while it is still loading.</summary>
        Task<Dictionary<string, object>> GetGameAsync();
    }

    internal sealed class LeagueClient : ILeagueClient
    {
        private const string GamePort = "2999", UsualFolder = @"C:\Riot Games\League of Legends";
        private const int TimeoutMs = 2000;
        private static readonly string ProductSettings = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            @"Riot Games\Metadata\league_of_legends.live\league_of_legends.live.product_settings.yaml");

        private static string FindFolder()
        {
            try
            {
                var match = Regex.Match(File.ReadAllText(ProductSettings), @"product_install_full_path:\s*""([^""]+)""");
                if (match.Success) return match.Groups[1].Value;
            }
            // Riot's own note is missing or unreadable, so try the usual place
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return UsualFolder;
        }

        /// <summary>How to reach League, or null while it is closed.</summary>
        private static (string Port, string Auth, int ProcessId)? FindLeague()
        {
            var api = LocalApi.ReadLockfile(Path.Combine(FindFolder(), "lockfile"));
            return api != null && IsLeague(api.Value.ProcessId) ? api : null;
        }

        private static object Get(string path)
        {
            var api = FindLeague();
            return api == null ? null : LocalApi.Send(api.Value.Port, path, api.Value.Auth, "GET", TimeoutMs);
        }

        /// <summary>A crash leaves the lockfile behind, and its port may belong to another program by now.</summary>
        private static bool IsLeague(int processId)
        {
            try
            {
                using (var p = Process.GetProcessById(processId))
                    return p.ProcessName.StartsWith("LeagueClient", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is Win32Exception) { return false; }
        }

        public Task<string> GetPhaseAsync() => Task.Run(() => FindLeague() == null ? "" : Get("/lol-gameflow/v1/gameflow-phase") as string);

        public Task<Dictionary<string, object>> GetChampSelectAsync() =>
            Task.Run(() => Get("/lol-champ-select/v1/session") as Dictionary<string, object>);

        public Task<HashSet<int>> GetPickableAsync() => Task.Run(() =>
            Get("/lol-champ-select/v1/pickable-champion-ids") is object[] ids && ids.Length > 0
                ? new HashSet<int>(ids.Select(id => (int)Json.ToNumber(id))) : null);

        public Task<Person> GetMeAsync() => Task.Run(() =>
        {
            var me = Get("/lol-summoner/v1/current-summoner") as Dictionary<string, object>;
            var region = Get("/riotclient/region-locale") as Dictionary<string, object>;
            var person = new Person
            {
                Name = me.Text("gameName"), Tag = me.Text("tagLine"), Server = Servers.FromRegion(region.Text("region")) ?? ""
            };
            return person.IsKnown ? person : null;
        });

        public Task<Dictionary<string, object>> GetGameAsync() =>
            Task.Run(() => LocalApi.Send(GamePort, "/liveclientdata/allgamedata", null, "GET", TimeoutMs) as Dictionary<string, object>);
    }
}
