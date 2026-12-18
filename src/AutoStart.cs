using System;
using System.IO;
using Microsoft.Win32;

namespace RiftKey
{
    /// <summary>Whether Windows opens RiftKey when you sign in to the PC.</summary>
    internal interface IAutoStart
    {
        bool IsOn { get; }
        void Set(bool on);
    }

    /// <summary>The per user Run list, the same place Task Manager's Startup tab shows.</summary>
    internal sealed class RegistryAutoStart : IAutoStart
    {
        public const string TrayArgument = "--tray";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "RiftKey";
        private readonly AppPaths _paths;

        public RegistryAutoStart(AppPaths paths) => _paths = paths;

        private string Command => $"\"{_paths.InstalledExe}\" {TrayArgument}";

        public bool IsOn
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) return key?.GetValue(Name) is string;
            }
        }

        public void Set(bool on)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) key.SetValue(Name, Command);
                else key.DeleteValue(Name, false);
            }
        }

        /// <summary>Keeps an entry that is already there pointing at the app after it moved.</summary>
        public void Refresh()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                if (!(key?.GetValue(Name) is string current) || current == Command) return;
            Set(true);
        }
    }

    /// <summary>Sandbox builds only: remembers the choice in a file and leaves Windows alone.</summary>
    internal sealed class PretendAutoStart : IAutoStart
    {
        private readonly string _file;
        public PretendAutoStart(AppPaths paths) => _file = Path.Combine(paths.Local, "autostart.txt");
        public bool IsOn => File.Exists(_file);
        public void Set(bool on)
        {
            if (on) File.WriteAllText(_file, "on");
            else File.Delete(_file);
        }
    }
}
