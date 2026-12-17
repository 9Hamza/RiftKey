using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace RiftKey.Tests
{
    public sealed class TempHome : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "riftkey-tests", Guid.NewGuid().ToString("N"));
        internal AppPaths Paths { get; }
        internal Log Log { get; }

        public TempHome()
        {
            Paths = new AppPaths(Path.Combine(_root, "local"), Path.Combine(_root, "home"));
            Log = new Log(Paths);
        }

        internal Store Open() => new Store(Paths, Log, "6.0.0");
        internal string Folder(string name) => Path.Combine(_root, name);
        public void Dispose() => Directory.Delete(_root, true);
    }

    public class StoreTests : IDisposable
    {
        private readonly TempHome _home = new TempHome();
        public void Dispose() => _home.Dispose();

        // Windows PowerShell's ConvertTo-Json writes this shape, double spaces included
        private const string FromScript = @"{
    ""version"":  ""5.5.1"",
    ""riotClientPath"":  ""C:\\Riot Games\\Riot Client\\RiotClientServices.exe"",
    ""active"":  ""a1"",
    ""welcomed"":  true,
    ""closeAfterSignIn"":  false,
    ""filter"":  ""f1"",
    ""folders"":  [ { ""id"":  ""f1"", ""name"":  ""NA \u0026 friends"" } ],
    ""accounts"":  [
        { ""id"":  ""a1"", ""label"":  """", ""username"":  ""one"", ""password"":  ""AAA="", ""riotId"":  ""One#NA1"", ""puuid"":  ""p1"", ""server"":  ""NA"", ""folder"":  ""f1"", ""lastUsed"":  ""2026-12-01T10:00:00.0000000Z"" },
        { ""id"":  ""a2"", ""username"":  ""two"", ""password"":  ""BBB="", ""folder"":  ""gone"" }
    ]
}";

        private Store WithAccounts(params (string Id, string Folder)[] accounts)
        {
            var store = _home.Open();
            store.AddFolder("f1", "One");
            store.AddFolder("f2", "Two");
            store.Accounts = accounts.Select(a => new Account { Id = a.Id, Username = a.Id, Folder = a.Folder }).ToList();
            return store;
        }

        private static string Order(Store s) => string.Join(" ", s.Accounts.Select(a => a.Id));

        [Fact]
        public void Reads_what_the_script_wrote()
        {
            File.WriteAllText(_home.Paths.DataFile, FromScript);
            var s = _home.Open();
            Assert.Equal("a1", s.Active);
            Assert.True(s.Welcomed);
            Assert.False(s.CloseAfterSignIn);
            Assert.True(s.AutoPlay); // missing, so the default
            Assert.Equal("NA & friends", s.Folders.Single().Name);
            Assert.Equal("One#NA1", s.Accounts[0].DisplayName);
            Assert.Equal("2026-12-01T10:00:00.0000000Z", s.Accounts[0].LastUsed);
            Assert.Equal("", s.Accounts[1].RiotId);
            Assert.Equal("No folder", s.FolderName(s.Accounts[1].Folder));
        }

        [Fact]
        public void Saving_and_reading_again_keeps_everything()
        {
            File.WriteAllText(_home.Paths.DataFile, FromScript);
            _home.Open().Save();
            var bytes = File.ReadAllBytes(_home.Paths.DataFile);
            Assert.Equal((byte)'{', bytes[0]); // no byte order mark
            var s = _home.Open();
            Assert.Equal("AAA=", s.Accounts[0].Password);
            Assert.Equal("f1", s.Filter);
            Assert.Equal(@"C:\Riot Games\Riot Client\RiotClientServices.exe", s.RiotClientPath);
            Assert.False(File.Exists(_home.Paths.DataFile + ".tmp"));
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("{ \"accounts\": [ ")]
        [InlineData("[]")]
        [InlineData("")]
        public void Damaged_file_is_kept_aside(string text)
        {
            File.WriteAllText(_home.Paths.DataFile, text);
            Assert.Empty(_home.Open().Accounts);
            Assert.Equal(text, File.ReadAllText(_home.Paths.DataFile + ".bad"));
        }

        [Fact]
        public void Locked_file_is_never_mistaken_for_an_empty_one()
        {
            File.WriteAllText(_home.Paths.DataFile, FromScript);
            using (File.Open(_home.Paths.DataFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.ThrowsAny<IOException>(() => _home.Open());
        }

        [Fact]
        public void Place_before_another_account_takes_its_folder_spot()
        {
            var s = WithAccounts(("a", "f1"), ("b", "f1"), ("c", "f2"));
            s.Place(s.FindAccount("c"), "f1", "b");
            Assert.Equal("a c b", Order(s));
            Assert.Equal("f1", s.FindAccount("c").Folder);
        }

        [Fact]
        public void Place_without_a_spot_goes_to_the_folder_end()
        {
            var s = WithAccounts(("a", "f1"), ("b", "f2"), ("c", "f1"), ("d", ""));
            s.Place(s.FindAccount("d"), "f2");
            Assert.Equal("a b d c", Order(s));
            s.Place(s.FindAccount("a"), "no such folder");
            Assert.Equal("", s.FindAccount("a").Folder);
        }

        [Fact]
        public void Deleting_a_folder_keeps_its_accounts()
        {
            var s = WithAccounts(("a", "f1"));
            s.Filter = "f1";
            s.DeleteFolder(s.FindFolder("f1"));
            Assert.Equal("", s.Accounts.Single().Folder);
            Assert.Equal("all", s.Filter);
        }

        [Fact]
        public void Folder_names_are_trimmed_capped_and_required()
        {
            Assert.Equal("Mains", Store.CleanName("  Mains "));
            Assert.Equal(32, Store.CleanName(new string('x', 50)).Length);
            Assert.Throws<ArgumentException>(() => Store.CleanName("  "));
        }

        [Fact]
        public void Reset_deletes_the_file_and_everything_in_memory()
        {
            var s = WithAccounts(("a", "f1"));
            s.Save();
            s.Reset();
            Assert.False(File.Exists(_home.Paths.DataFile));
            Assert.Empty(s.Accounts);
            Assert.False(s.Welcomed);
        }

        [Fact]
        public void Vault_opens_passwords_the_script_locked()
        {
            var blob = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes("pä$$ 1"),
                Encoding.UTF8.GetBytes("LeagueSwitcher.v2"), DataProtectionScope.CurrentUser));
            Assert.Equal("pä$$ 1", new string(Vault.Unprotect(blob)));
            Assert.Equal("again", new string(Vault.Unprotect(Vault.Protect("again"))));
            Assert.False(Vault.TryUnprotect("AAAA", out _));
            Assert.False(Vault.TryUnprotect("not base64!", out _));
        }

        [Theory]
        [InlineData("na1", "NA")] [InlineData("EUW1", "EUW")] [InlineData("eun1", "EUNE")] [InlineData("la1", "LAN")]
        [InlineData("la2", "LAS")] [InlineData("me1", "ME")] [InlineData("ph2", "SEA")] [InlineData("oc1", "OCE")]
        [InlineData("zz", null)] [InlineData("", null)]
        public void Regions_map_to_servers(string region, string server) => Assert.Equal(server, Servers.FromRegion(region));

        [Fact]
        public void Moving_home_takes_the_data_and_refuses_to_overwrite_other_accounts()
        {
            var s = WithAccounts(("a", "f1"));
            s.Save();
            var self = typeof(Store).Assembly.Location;
            var old = _home.Paths.Home;
            Directory.CreateDirectory(_home.Folder("taken"));
            File.WriteAllText(Path.Combine(_home.Folder("taken"), "accounts.json"), "{}");
            Assert.Throws<InvalidOperationException>(() => Installer.MoveHome(_home.Paths, _home.Log, self, _home.Folder("taken")));
            Assert.Equal(old, _home.Paths.Home);

            Installer.MoveHome(_home.Paths, _home.Log, self, _home.Folder("new"));
            Assert.Equal("a", _home.Open().Accounts.Single().Id);
            Assert.True(File.Exists(_home.Paths.InstalledExe));
            Assert.False(File.Exists(Path.Combine(old, "accounts.json")));
            Assert.Equal(_home.Folder("new"), File.ReadAllText(_home.Paths.HomePointer));
        }

        [Fact]
        public void A_folder_that_is_out_of_reach_is_not_replaced_without_asking()
        {
            var appData = _home.Folder("appdata");
            var pointer = Path.Combine(appData, "RiftKey", "home.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(pointer));
            File.WriteAllText(pointer, _home.Folder("unplugged"));
            string asked = null;
            Assert.Null(AppPaths.Find(appData, missing => { asked = missing; return false; }));
            Assert.Equal(_home.Folder("unplugged"), asked);
            Assert.Equal(_home.Folder("unplugged"), File.ReadAllText(pointer));
        }

        [Fact]
        public void Moving_there_and_back_again_works_before_a_restart()
        {
            var first = _home.Paths.Home;
            var self = _home.Paths.InstalledExe;
            File.WriteAllText(self, "app");
            _home.Open().Save();
            Installer.MoveHome(_home.Paths, _home.Log, self, _home.Folder("new"));
            Installer.MoveHome(_home.Paths, _home.Log, self, first);
            Assert.Equal(first, _home.Paths.Home);
            Assert.True(File.Exists(_home.Paths.DataFile));
            Assert.False(File.Exists(Path.Combine(_home.Folder("new"), "accounts.json")));
        }

        [Fact]
        public void A_failed_move_can_be_tried_again()
        {
            _home.Open().Save();
            var target = _home.Folder("new");
            Assert.ThrowsAny<IOException>(() => Installer.MoveHome(_home.Paths, _home.Log, _home.Folder("no.exe"), target));
            Assert.False(File.Exists(Path.Combine(target, "accounts.json")));
            Assert.True(File.Exists(_home.Paths.DataFile));
        }

        [Fact]
        public void Installing_copies_once_and_then_runs_in_place()
        {
            var self = typeof(Store).Assembly.Location;
            Assert.Equal(_home.Paths.InstalledExe, Installer.Install(_home.Paths, _home.Log, self));
            Assert.Null(Installer.Install(_home.Paths, _home.Log, _home.Paths.InstalledExe));
        }
    }
}
