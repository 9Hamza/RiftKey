using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace RiftKey
{
    /// <summary>Something read from a site. IsStale means the site did not answer and this is what it said last time.</summary>
    internal struct Cached<T>
    {
        public T Value;
        public bool IsStale;
    }

    /// <summary>
    /// Keeps what the stats sites said in files of its own, so they are asked about once a day at most,
    /// and so RiftKey can still show the last known numbers when a site is down or has changed.
    /// It never holds a player's name.
    /// </summary>
    internal sealed class SiteCache
    {
        private static readonly TimeSpan TooOld = TimeSpan.FromDays(21);
        private readonly string _folder;
        private readonly Func<DateTime> _now;

        public SiteCache(string folder, Func<DateTime> now = null)
        {
            _folder = folder;
            _now = now ?? (() => DateTime.UtcNow);
        }

        /// <summary>True for the ways a site can let RiftKey down: no answer, a refusal, or an answer in a shape it does not know.</summary>
        public static bool IsSiteTrouble(Exception ex) =>
            ex is HttpRequestException || ex is TaskCanceledException || ex is SiteRefusedException || ex is FormatException
            || ex is ArgumentException || ex is InvalidCastException || ex is IndexOutOfRangeException || ex is NullReferenceException
            || ex is System.Collections.Generic.KeyNotFoundException || ex is InvalidOperationException;

        /// <summary>
        /// The saved answer while it is young enough, otherwise a new one. An answer is only saved once
        /// <paramref name="read"/> has understood it, so a site that changes cannot wipe out good numbers.
        /// </summary>
        public async Task<Cached<T>> GetAsync<T>(string key, TimeSpan keep, Func<Task<string>> load, Func<string, T> read)
        {
            var file = FileOf(key);
            var saved = Read(file, out var age);
            if (saved != null && age < keep)
            {
                try { return new Cached<T> { Value = read(saved) }; }
                catch (Exception ex) when (IsSiteTrouble(ex)) { saved = null; } // a damaged file: ask again
            }
            try
            {
                var text = await load();
                var value = read(text);
                Write(file, text);
                return new Cached<T> { Value = value };
            }
            catch (Exception ex) when (saved != null && IsSiteTrouble(ex))
            {
                return new Cached<T> { Value = read(saved), IsStale = true };
            }
        }

        public void Clear()
        {
            foreach (var file in Files()) Delete(file);
        }

        /// <summary>Old patches are never asked for again, so their files only take up room.</summary>
        public void DropOld()
        {
            foreach (var file in Files().Where(f => _now() - File.GetLastWriteTimeUtc(f) > TooOld)) Delete(file);
        }

        private string[] Files()
        {
            try { return Directory.Exists(_folder) ? Directory.GetFiles(_folder, "*.json") : new string[0]; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return new string[0]; }
        }

        private static void Delete(string file)
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        private string FileOf(string key) =>
            Path.Combine(_folder, new string(key.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c == '.' ? c : '_').ToArray()) + ".json");

        private string Read(string file, out TimeSpan age)
        {
            age = TimeSpan.MaxValue;
            try
            {
                if (!File.Exists(file)) return null;
                age = _now() - File.GetLastWriteTimeUtc(file);
                return File.ReadAllText(file);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        /// <summary>Not being able to save only means asking again next time.</summary>
        private void Write(string file, string text)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                File.WriteAllText(file, text);
                File.SetLastWriteTimeUtc(file, _now());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
    }
}
