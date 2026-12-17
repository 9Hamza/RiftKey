using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RiftKey
{
    internal enum Found { Waiting, Yes, No, Failed }

    /// <summary>Something asked from the internet. Value is only set once Found is Yes.</summary>
    internal struct Answer<T> where T : class
    {
        public Found Found;
        public T Value;
    }

    /// <summary>
    /// Remembers answers so nothing is asked twice, and tries again a while after a failure.
    /// Used from the window's thread only.
    /// </summary>
    internal sealed class Lookups
    {
        private sealed class Entry
        {
            public Found Found = Found.Waiting;
            public object Value;
            public DateTime GoodUntil = DateTime.MaxValue;
        }

        private const int MaxEntries = 400;
        private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(20);
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();
        private readonly Func<DateTime> _now;
        private readonly Action<string, Exception> _failed;

        /// <summary>An answer came in later than it was asked for.</summary>
        public event Action Arrived;

        public Lookups(Action<string, Exception> failed, Func<DateTime> now = null)
        {
            _failed = failed;
            _now = now ?? (() => DateTime.UtcNow);
        }

        /// <summary>What is known right now. Starts asking when nothing is. The load gives null for "there is no such thing".</summary>
        public Answer<T> Get<T>(string key, TimeSpan keep, Func<Task<T>> load) where T : class
        {
            if (!_entries.TryGetValue(key, out var entry) || _now() >= entry.GoodUntil)
            {
                if (_entries.Count >= MaxEntries) DropOldest();
                entry = _entries[key] = new Entry();
                Load(key, entry, keep, load);
            }
            return new Answer<T> { Found = entry.Found, Value = (T)entry.Value };
        }

        /// <summary>Makes room for half as many again. What is still being asked stays, so it is not asked twice.</summary>
        private void DropOldest()
        {
            var old = _entries.Where(e => e.Value.Found != Found.Waiting).OrderBy(e => e.Value.GoodUntil).Take(MaxEntries / 2).Select(e => e.Key).ToList();
            foreach (var key in old) _entries.Remove(key);
        }

        private async void Load<T>(string key, Entry entry, TimeSpan keep, Func<Task<T>> load) where T : class
        {
            var wasLater = false;
            try
            {
                var task = load();
                wasLater = !task.IsCompleted;
                entry.Value = await task;
                entry.Found = entry.Value == null ? Found.No : Found.Yes;
                entry.GoodUntil = _now() + keep;
            }
            catch (Exception ex)
            {
                entry.Found = Found.Failed;
                entry.GoodUntil = _now() + RetryAfter;
                _failed(key, ex);
            }
            if (wasLater) Arrived?.Invoke();
        }
    }
}
