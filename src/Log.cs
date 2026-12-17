using System;
using System.IO;

namespace RiftKey
{
    /// <summary>Plain text log in the app folder. Never pass a password to it.</summary>
    internal sealed class Log
    {
        private const long MaxBytes = 256 * 1024;
        private readonly AppPaths _paths;
        private readonly object _gate = new object();

        public Log(AppPaths paths)
        {
            _paths = paths;
            try
            {
                var info = new FileInfo(paths.LogFile);
                if (info.Exists && info.Length > MaxBytes) info.Delete();
            }
            catch (IOException) { /* another program has it open; keep appending */ }
            catch (UnauthorizedAccessException) { }
        }

        public void Write(string message)
        {
            lock (_gate)
            {
                // Logging must never be the reason the app stops
                try { File.AppendAllText(_paths.LogFile, $"{DateTime.Now:yyyy-MM-ddTHH:mm:ss}  {message}\r\n"); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        public void Error(string what, Exception ex) => Write($"{what}: {ex.Message}\r\n{ex.StackTrace}");
    }
}
