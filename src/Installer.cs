using System;
using System.Diagnostics;
using System.IO;

namespace RiftKey
{
    /// <summary>Keeps one copy of the app, in the app folder, wherever it is started from.</summary>
    internal static class Installer
    {
        /// <summary>Copies this exe into the app folder if it is not older. Returns the exe to start, or null to carry on here.</summary>
        public static string Install(AppPaths paths, Log log, string self)
        {
            var installed = paths.InstalledExe;
            if (AppPaths.Same(self, installed)) return null;
            try
            {
                if (!File.Exists(installed) || VersionOf(self) >= VersionOf(installed))
                {
                    // Beside it, then swapped, so a crash can not leave half an app behind
                    var fresh = installed + ".new";
                    File.Copy(self, fresh, true);
                    if (File.Exists(installed)) File.Replace(fresh, installed, null);
                    else File.Move(fresh, installed);
                    log.Write($"Installed version {VersionOf(self)} in {paths.Home}");
                }
                return installed;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                log.Error("Could not install into the app folder, running from here", ex);
                return null;
            }
        }

        private static Version VersionOf(string exe)
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
        }

        /// <summary>Moves the accounts, the log and the app. Everything is copied before anything is removed.</summary>
        public static void MoveHome(AppPaths paths, Log log, string self, string target)
        {
            var old = paths.Home;
            if (AppPaths.Same(old, target)) return;
            Directory.CreateDirectory(target);
            if (File.Exists(Path.Combine(target, "accounts.json")))
                throw new InvalidOperationException("That folder already holds saved accounts.");

            var moved = new[] { "accounts.json", "accounts.json.bad", "riftkey.log" };
            var exe = Path.Combine(target, AppPaths.ExeName);
            try
            {
                // Moving back to where this copy still runs from
                if (!AppPaths.Same(self, exe)) File.Copy(self, exe, true);
                foreach (var name in moved)
                    if (File.Exists(Path.Combine(old, name))) File.Copy(Path.Combine(old, name), Path.Combine(target, name), true);
                paths.ChangeHome(target);
            }
            catch
            {
                // Left behind, it would make the next try look like the folder is taken
                TryDelete(Path.Combine(target, "accounts.json"), log);
                throw;
            }
            foreach (var name in moved) TryDelete(Path.Combine(old, name), log);
            // Windows will not delete a running exe, so the next start does it
            File.WriteAllText(paths.LeftoverPointer, Path.Combine(old, AppPaths.ExeName));
            log.Write($"App folder moved from {old} to {target}");
        }

        private static void TryDelete(string file, Log log)
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { log.Error($"Could not remove {file}", ex); }
        }

        public static void RemoveLeftover(AppPaths paths, Log log, string self)
        {
            if (!File.Exists(paths.LeftoverPointer)) return;
            try
            {
                var leftover = File.ReadAllText(paths.LeftoverPointer).Trim();
                var isOurs = string.Equals(Path.GetFileName(leftover), AppPaths.ExeName, StringComparison.OrdinalIgnoreCase);
                if (isOurs && !AppPaths.Same(leftover, self) && !AppPaths.Same(leftover, paths.InstalledExe)) File.Delete(leftover);
                File.Delete(paths.LeftoverPointer);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                log.Write($"Could not remove the old copy yet: {ex.Message}");
            }
        }
    }
}
