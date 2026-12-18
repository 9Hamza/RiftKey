using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RiftKey
{
    /// <summary>Where RiftKey keeps things. Home holds the app, accounts.json and the log.</summary>
    internal sealed class AppPaths
    {
        public const string ExeName = "RiftKey.exe";

        public string Local { get; }
        public string Home { get; private set; }

        public string DataFile => Path.Combine(Home, "accounts.json");
        public string LogFile => Path.Combine(Home, "riftkey.log");
        public string InstalledExe => Path.Combine(Home, ExeName);
        public string WebViewData => Path.Combine(Local, "WebView2");
        public string HomePointer => Path.Combine(Local, "home.txt");
        public string RanksFile => Path.Combine(Local, "ranks.json");
        /// <summary>What the stats sites said, kept apart from the accounts.</summary>
        public string SiteCache => Path.Combine(Local, "sites");
        public string WindowFile => Path.Combine(Local, "window.txt");
        public string LeftoverPointer => Path.Combine(Local, "leftover.txt");

        public AppPaths(string local, string home)
        {
            Local = local;
            Home = home;
            Directory.CreateDirectory(local);
            Directory.CreateDirectory(home);
        }

        /// <summary>
        /// Null if the known folder is out of reach, such as on an unplugged drive, and the user would rather
        /// bring it back than start over. Falling back quietly would look like every account was gone.
        /// </summary>
        public static AppPaths Find(string appData, Func<string, bool> startOver)
        {
            var local = Path.Combine(appData, "RiftKey");
            var pointer = Path.Combine(local, "home.txt");
            var known = File.Exists(pointer) ? File.ReadAllText(pointer).Trim() : "";
            if (known.Length > 0 && !Directory.Exists(known) && !startOver(known)) return null;

            var home = ReadPointer(pointer)
                       ?? ReadPointer(Path.Combine(appData, "LeagueSwitcher", "home.txt"))
                       ?? FindLeagueDocuments();
            var paths = new AppPaths(local, home);
            paths.SavePointer();
            return paths;
        }

        public void ChangeHome(string home)
        {
            Home = home;
            SavePointer();
        }

        private void SavePointer() => File.WriteAllText(HomePointer, Home);

        private static string ReadPointer(string file)
        {
            if (!File.Exists(file)) return null;
            var dir = File.ReadAllText(file).Trim();
            return dir.Length > 0 && Directory.Exists(dir) ? dir : null;
        }

        private static string FindLeagueDocuments()
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var candidates = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Path.Combine(profile, "Documents"),
                Path.Combine(profile, "OneDrive", "Documents")
            }.Where(d => !string.IsNullOrEmpty(d)).Select(d => Path.Combine(d, "League of Legends")).ToList();
            return candidates.FirstOrDefault(Directory.Exists) ?? candidates[0];
        }

        public static bool Same(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }
    }
}
