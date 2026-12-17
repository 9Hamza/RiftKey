#if SANDBOX
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RiftKey
{
    /// <summary>Sandbox builds only: plays back a League session from live.json in the sandbox folder.</summary>
    internal sealed class PretendLeague : ILeagueClient
    {
        private static Dictionary<string, object> Read()
        {
            var file = Path.Combine(Environment.GetEnvironmentVariable("RIFTKEY_SANDBOX") ?? "", "live.json");
            try { return Json.ParseObject(File.ReadAllText(file)); }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException) { return null; }
        }

        public Task<string> GetPhaseAsync() => Task.FromResult(Read().Text("phase"));
        public Task<Dictionary<string, object>> GetChampSelectAsync() => Task.FromResult(Read().Map("draft"));
        public Task<Dictionary<string, object>> GetGameAsync() => Task.FromResult(Read().Map("game"));

        public Task<HashSet<int>> GetPickableAsync()
        {
            var ids = Read().List("pickable");
            return Task.FromResult(ids.Length == 0 ? null : new HashSet<int>(ids.Select(id => (int)Json.ToNumber(id))));
        }

        public Task<Person> GetMeAsync()
        {
            var me = Read().Map("me");
            return Task.FromResult(me == null ? null : new Person { Name = me.Text("name"), Tag = me.Text("tag"), Server = me.Text("server") });
        }
    }
}
#endif
