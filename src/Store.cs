using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RiftKey
{
    internal sealed class Account
    {
        public string Id = Guid.NewGuid().ToString();
        public string Label = "", Username = "", Password = "", RiotId = "", Puuid = "";
        public string Server = "", Folder = "", LastUsed = "";

        public string DisplayName => Label.Length > 0 ? Label : RiotId.Length > 0 ? RiotId : Username;
    }

    internal sealed class Folder
    {
        public string Id, Name;
    }

    /// <summary>accounts.json, in exactly the format the PowerShell version reads and writes.</summary>
    internal sealed class Store
    {
        public const int FolderNameMax = 32;

        private readonly AppPaths _paths;
        private readonly Log _log;
        private readonly string _version;

        public string RiotClientPath, Active;
        public string Filter = "all";
        public bool Welcomed, DesktopAsked, RenameAsked;
        public bool CloseAfterSignIn, AutoPlay = true;
        public List<Folder> Folders = new List<Folder>();
        public List<Account> Accounts = new List<Account>();

        public Store(AppPaths paths, Log log, string version)
        {
            _paths = paths;
            _log = log;
            _version = version;
            Load();
        }

        private void Load()
        {
            if (!File.Exists(_paths.DataFile)) return;
            try
            {
                var j = Json.ParseObject(File.ReadAllText(_paths.DataFile))
                        ?? throw new InvalidDataException("accounts.json does not hold an object");
                Read(j);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is InvalidDataException)
            {
                // Damaged, not just locked: keep a copy and start empty. A locked file throws IOException and
                // stops the start instead, so it is never mistaken for an empty one and saved over.
                _log.Error("Could not read accounts file", ex);
                File.Copy(_paths.DataFile, _paths.DataFile + ".bad", true);
            }
        }

        private void Read(Dictionary<string, object> j)
        {
            RiotClientPath = NullIfEmpty(j.Text("riotClientPath"));
            Active = NullIfEmpty(j.Text("active"));
            Welcomed = j.Flag("welcomed");
            CloseAfterSignIn = j.Flag("closeAfterSignIn");
            AutoPlay = j.Flag("autoPlay", true);
            DesktopAsked = j.Flag("desktopAsked");
            RenameAsked = j.Flag("renameAsked");
            Filter = NullIfEmpty(j.Text("filter")) ?? "all";
            Folders = j.Items("folders").Where(f => f.Text("id").Length > 0)
                .Select(f => new Folder { Id = f.Text("id"), Name = f.Text("name") }).ToList();
            Accounts = j.Items("accounts").Where(a => a.Text("id").Length > 0).Select(a => new Account
            {
                Id = a.Text("id"), Label = a.Text("label"), Username = a.Text("username"),
                Password = a.Text("password"), RiotId = a.Text("riotId"), Puuid = a.Text("puuid"),
                Server = a.Text("server"), Folder = a.Text("folder"), LastUsed = a.Text("lastUsed")
            }).ToList();
        }

        private static string NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

        public void Save()
        {
            var data = new Dictionary<string, object>
            {
                ["version"] = _version,
                ["riotClientPath"] = RiotClientPath,
                ["active"] = Active,
                ["welcomed"] = Welcomed,
                ["closeAfterSignIn"] = CloseAfterSignIn,
                ["autoPlay"] = AutoPlay,
                ["desktopAsked"] = DesktopAsked,
                ["renameAsked"] = RenameAsked,
                ["filter"] = Filter,
                ["folders"] = Folders.Select(f => new Dictionary<string, object> { ["id"] = f.Id, ["name"] = f.Name }).ToList(),
                ["accounts"] = Accounts.Select(a => new Dictionary<string, object>
                {
                    ["id"] = a.Id, ["label"] = a.Label, ["username"] = a.Username, ["password"] = a.Password,
                    ["riotId"] = a.RiotId, ["puuid"] = a.Puuid, ["server"] = a.Server, ["folder"] = a.Folder,
                    ["lastUsed"] = a.LastUsed
                }).ToList()
            };
            // Write beside it, then swap, so a crash or power cut can never leave half a file
            var temp = _paths.DataFile + ".tmp";
            File.WriteAllText(temp, Json.Pretty(data), new UTF8Encoding(false));
            if (File.Exists(_paths.DataFile)) File.Replace(temp, _paths.DataFile, null);
            else File.Move(temp, _paths.DataFile);
        }

        public void Reset()
        {
            File.Delete(_paths.DataFile);
            File.Delete(_paths.DataFile + ".bad");
            RiotClientPath = Active = null;
            Filter = "all";
            Welcomed = DesktopAsked = RenameAsked = false;
            CloseAfterSignIn = false;
            AutoPlay = true;
            Folders = new List<Folder>();
            Accounts = new List<Account>();
        }

        public Account FindAccount(string id) => Accounts.FirstOrDefault(a => a.Id == id);
        public Folder FindFolder(string id) => Folders.FirstOrDefault(f => f.Id == id);
        public string FolderName(string id) => FindFolder(id)?.Name ?? "No folder";
        private string FolderKey(Account a) => FindFolder(a.Folder)?.Id ?? "";

        public Folder AddFolder(string id, string name)
        {
            var folder = new Folder { Id = id, Name = CleanName(name) };
            if (FindFolder(id) != null) throw new InvalidOperationException("That folder already exists.");
            Folders = Folders.Append(folder).ToList();
            return folder;
        }

        public static string CleanName(string name)
        {
            var clean = (name ?? "").Trim();
            if (clean.Length == 0) throw new ArgumentException("Type a name first.");
            return clean.Length > FolderNameMax ? clean.Substring(0, FolderNameMax) : clean;
        }

        public void DeleteFolder(Folder folder)
        {
            foreach (var a in Accounts.Where(a => a.Folder == folder.Id)) a.Folder = "";
            Folders = Folders.Where(f => f != folder).ToList();
            if (Filter == folder.Id) Filter = "all";
        }

        public void RemoveAccount(Account account)
        {
            Accounts = Accounts.Where(a => a != account).ToList();
            if (Active == account.Id) Active = null;
        }

        /// <summary>Puts an account in a folder ("" for none), before another account or at the folder's end.</summary>
        public void Place(Account account, string folder, string beforeId = null)
        {
            account.Folder = FindFolder(folder)?.Id ?? "";
            var rest = Accounts.Where(a => a != account).ToList();
            var at = string.IsNullOrEmpty(beforeId) ? -1 : rest.FindIndex(a => a.Id == beforeId);
            if (at < 0)
            {
                var last = rest.FindLastIndex(a => FolderKey(a) == account.Folder);
                at = last < 0 ? rest.Count : last + 1;
            }
            rest.Insert(at, account);
            Accounts = rest;
        }
    }
}
