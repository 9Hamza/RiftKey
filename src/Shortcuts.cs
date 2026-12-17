using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace RiftKey
{
    /// <summary>The Desktop and Start menu shortcuts.</summary>
    internal sealed class Shortcuts
    {
        private readonly AppPaths _paths;
        private readonly Store _store;
        private readonly Log _log;
        private readonly string _programs;

        public string Desktop { get; }
        public string StartMenu { get; }

        public Shortcuts(AppPaths paths, Store store, Log log, string desktopFolder, string programsFolder)
        {
            _paths = paths;
            _store = store;
            _log = log;
            _programs = programsFolder;
            Desktop = Path.Combine(desktopFolder, "RiftKey.lnk");
            StartMenu = Path.Combine(programsFolder, "RiftKey.lnk");
        }

        public static bool Exists(string link) => File.Exists(link);

        /// <summary>True when the shortcut opens something other than the app where it lives now.</summary>
        public bool IsStale(string link)
        {
            if (!Exists(link)) return false;
            try { return !AppPaths.Same(TargetOf(link), _paths.InstalledExe); }
            // Windows Script Host can be switched off, and the window must still open then
            catch (Exception ex) when (ex is COMException || ex is ArgumentException || ex is InvalidOperationException || ex is NotSupportedException || ex is RuntimeBinderException)
            {
                _log.Error("Could not read a shortcut", ex);
                return false;
            }
        }

        public void Set(string link, bool on)
        {
            if (on) Create(link);
            else File.Delete(link);
        }

        private void Create(string link)
        {
            dynamic shortcut = Shell().CreateShortcut(link);
            shortcut.TargetPath = _paths.InstalledExe;
            shortcut.Arguments = "";
            shortcut.WorkingDirectory = _paths.Home;
            shortcut.WindowStyle = 1;
            shortcut.Description = "Sign in to your League of Legends accounts";
            shortcut.IconLocation = (LeagueIconFile() ?? _paths.InstalledExe) + ",0";
            shortcut.Save();
            _log.Write($"Shortcut created at {link}");
        }

        private static string TargetOf(string link)
        {
            object shell = Shell();
            try { return (string)((dynamic)shell).CreateShortcut(link).TargetPath; }
            finally { Marshal.ReleaseComObject(shell); }
        }

        private static dynamic Shell() => Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));

        /// <summary>Keeps an existing Start menu entry pointing at the app. Never adds one by itself.</summary>
        public void RefreshStartMenu()
        {
            try
            {
                var old = Path.Combine(_programs, "League Switcher.lnk");
                if (Exists(old))
                {
                    if (!Exists(StartMenu)) Create(StartMenu);
                    File.Delete(old);
                }
                if (IsStale(StartMenu)) Create(StartMenu);
            }
            catch (Exception ex) { _log.Error("Start menu shortcut", ex); } // a shortcut must not stop the app opening
        }

        public string LeagueIconFile()
        {
            var riot = _store.RiotClientPath;
            var root = string.IsNullOrEmpty(riot) ? null : Path.GetDirectoryName(Path.GetDirectoryName(riot));
            return new[]
            {
                root == null ? null : Path.Combine(root, "League of Legends", "LeagueClient.exe"),
                riot,
                @"C:\Riot Games\League of Legends\LeagueClient.exe"
            }.FirstOrDefault(f => !string.IsNullOrEmpty(f) && File.Exists(f));
        }
    }
}
