using System;
using System.IO;
using System.Net;
using System.Text;

namespace RiftKey
{
    /// <summary>Talks to Riot programs on this PC. Nothing here can reach the internet.</summary>
    internal static class LocalApi
    {
        /// <summary>How to reach a running Riot program. Null when its lockfile is not there.</summary>
        public static (string Port, string Auth, int ProcessId)? ReadLockfile(string path)
        {
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(file))
                {
                    var parts = reader.ReadToEnd().Trim().Split(':');
                    if (parts.Length < 5 || !int.TryParse(parts[1], out var id) || !ushort.TryParse(parts[2], out _)) return null;
                    return (parts[2], "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("riot:" + parts[3])), id);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        /// <summary>Null when nothing answered, which is normal while a program starts or after it closed.</summary>
        public static object Send(string port, string path, string auth = null, string method = "GET", int timeoutMs = 4000)
        {
            var request = WebRequest.CreateHttp($"https://127.0.0.1:{port}{path}");
            request.Method = method;
            request.Timeout = request.ReadWriteTimeout = timeoutMs;
            request.Proxy = null;
            request.AllowAutoRedirect = false;
            if (auth != null) request.Headers[HttpRequestHeader.Authorization] = auth;
            // Riot signs its local certificate itself. This request only ever goes to 127.0.0.1.
            request.ServerCertificateValidationCallback = (_, __, ___, ____) => true;
            if (method == "POST") request.ContentLength = 0;
            try
            {
                using (var response = request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                    return Json.ParseAny(reader.ReadToEnd());
            }
            catch (Exception ex) when (ex is WebException || ex is IOException || ex is ArgumentException || ex is InvalidOperationException)
            {
                // Left open, a refused request would hold one of the few connections allowed to this port
                (ex as WebException)?.Response?.Dispose();
                return null;
            }
        }
    }
}
