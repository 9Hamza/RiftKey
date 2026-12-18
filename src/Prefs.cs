using System;
using System.Collections.Generic;
using System.IO;

namespace RiftKey
{
    /// <summary>Small things this PC remembers that do not belong in accounts.json.</summary>
    internal sealed class Prefs
    {
        private readonly string _file;
        private readonly Dictionary<string, object> _values = new Dictionary<string, object>();

        public Prefs(AppPaths paths)
        {
            _file = Path.Combine(paths.Local, "prefs.json");
            try
            {
                if (File.Exists(_file)) _values = Json.ParseObject(File.ReadAllText(_file)) ?? _values;
            }
            // Unreadable only means the one time hints show again
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException) { }
        }

        public bool Has(string key) => _values.Flag(key);

        public void Mark(string key)
        {
            _values[key] = true;
            try { File.WriteAllText(_file, Json.Pretty(_values)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
    }
}
