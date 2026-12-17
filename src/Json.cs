using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;

namespace RiftKey
{
    /// <summary>JSON with what Windows already has, so there is no library to ship.</summary>
    internal static class Json
    {
        private static JavaScriptSerializer Serializer() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public static Dictionary<string, object> ParseObject(string text) =>
            Serializer().DeserializeObject(text.TrimStart('﻿')) as Dictionary<string, object>;

        /// <summary>For answers that can be a bare number, text or list.</summary>
        public static object ParseAny(string text) => Serializer().DeserializeObject(text.TrimStart('\uFEFF'));

        public static string Compact(object value) => Serializer().Serialize(value);

        public static string Pretty(object value, int depth = 0)
        {
            var pad = new string(' ', depth * 2);
            var inner = pad + "  ";
            if (value is IDictionary<string, object> map)
            {
                if (map.Count == 0) return "{}";
                var lines = map.Select(p => $"{inner}{Compact(p.Key)}: {Pretty(p.Value, depth + 1)}");
                return "{\r\n" + string.Join(",\r\n", lines) + "\r\n" + pad + "}";
            }
            if (value is IEnumerable list && !(value is string))
            {
                var lines = list.Cast<object>().Select(v => inner + Pretty(v, depth + 1)).ToList();
                return lines.Count == 0 ? "[]" : "[\r\n" + string.Join(",\r\n", lines) + "\r\n" + pad + "]";
            }
            return Compact(value);
        }

        public static string Text(this IDictionary<string, object> map, string key) =>
            map != null && map.TryGetValue(key, out var v) && v != null
                ? System.Convert.ToString(v, CultureInfo.InvariantCulture) : "";

        public static bool Flag(this IDictionary<string, object> map, string key, bool fallback = false) =>
            map != null && map.TryGetValue(key, out var v) && v is bool b ? b : fallback;

        public static double Number(this IDictionary<string, object> map, string key) =>
            map != null && map.TryGetValue(key, out var v) ? ToNumber(v) : 0;

        public static double ToNumber(object value) =>
            value is int || value is long || value is decimal || value is double
                ? System.Convert.ToDouble(value, CultureInfo.InvariantCulture) : 0;

        /// <summary>Zero when it is missing or too big to be a real count or id.</summary>
        public static int Whole(this IDictionary<string, object> map, string key)
        {
            var number = map.Number(key);
            return number > int.MinValue && number < int.MaxValue ? (int)number : 0;
        }

        public static Dictionary<string, object> Map(this IDictionary<string, object> map, string key) =>
            map != null && map.TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;

        public static object[] List(this IDictionary<string, object> map, string key) =>
            map != null && map.TryGetValue(key, out var v) && v is object[] items ? items : new object[0];

        public static IEnumerable<Dictionary<string, object>> Items(this IDictionary<string, object> map, string key) =>
            map != null && map.TryGetValue(key, out var v) && v is object[] items
                ? items.OfType<Dictionary<string, object>>() : Enumerable.Empty<Dictionary<string, object>>();
    }
}
