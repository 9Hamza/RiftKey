using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RiftKey
{
    /// <summary>
    /// OP.GG answers most questions in a short form: a list of "class Name: field,field" lines, then one value such as
    /// Name("text",0.51,[Other(1)]). This turns that into the same maps and lists that JSON gives.
    /// </summary>
    internal sealed class OpGgText
    {
        private const int MaxDepth = 64;
        private readonly Dictionary<string, string[]> _fields = new Dictionary<string, string[]>();
        private readonly string _text;
        private int _at, _depth;

        private OpGgText(string text) => _text = text;

        public static Dictionary<string, object> Parse(string text)
        {
            var reader = new OpGgText(text);
            reader.ReadClasses();
            return reader.ReadValue() as Dictionary<string, object> ?? throw reader.Unexpected();
        }

        private void ReadClasses()
        {
            const string start = "class ";
            while (string.CompareOrdinal(_text, _at, start, 0, start.Length) == 0)
            {
                var end = _text.IndexOf('\n', _at);
                if (end < 0) end = _text.Length;
                var line = _text.Substring(_at + start.Length, end - _at - start.Length).Trim();
                var colon = line.IndexOf(':');
                if (colon < 0) throw Unexpected();
                _fields[line.Substring(0, colon)] = line.Substring(colon + 1).Trim().Split(',');
                _at = Math.Min(end + 1, _text.Length);
            }
        }

        private FormatException Unexpected() => new FormatException($"OP.GG sent something unexpected at {_at}");

        private char Peek()
        {
            while (_at < _text.Length && char.IsWhiteSpace(_text[_at])) _at++;
            return _at < _text.Length ? _text[_at] : '\0';
        }

        private object ReadValue()
        {
            if (++_depth > MaxDepth) throw Unexpected();
            var next = Peek();
            object value;
            if (next == '[') { _at++; value = ReadUntil(']').ToArray(); }
            else if (next == '"') value = ReadText();
            else if (next == '-' || char.IsDigit(next)) value = ReadNumber();
            else if (char.IsLetter(next) || next == '_') value = ReadNamed();
            else throw Unexpected();
            _depth--;
            return value;
        }

        private List<object> ReadUntil(char end)
        {
            var values = new List<object>();
            while (Peek() != end)
            {
                if (values.Count > 0)
                {
                    if (Peek() != ',') throw Unexpected();
                    _at++;
                }
                values.Add(ReadValue());
            }
            _at++;
            return values;
        }

        private object ReadNamed()
        {
            var start = _at;
            while (_at < _text.Length && (char.IsLetterOrDigit(_text[_at]) || _text[_at] == '_')) _at++;
            var name = _text.Substring(start, _at - start);
            if (Peek() != '(') return ReadWord(name);
            _at++;
            var values = ReadUntil(')');
            if (!_fields.TryGetValue(name, out var fields) || fields.Length < values.Count) throw Unexpected();
            var map = new Dictionary<string, object>();
            for (var i = 0; i < values.Count; i++) map[fields[i].Trim()] = values[i];
            return map;
        }

        private object ReadWord(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "true": return true;
                case "false": return false;
                case "null": case "none": return null;
                default: throw Unexpected();
            }
        }

        private object ReadNumber()
        {
            var start = _at;
            while (_at < _text.Length && (char.IsDigit(_text[_at]) || "+-.eE".IndexOf(_text[_at]) >= 0)) _at++;
            return double.TryParse(_text.Substring(start, _at - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                ? number : throw Unexpected();
        }

        private string ReadText()
        {
            var text = new StringBuilder();
            for (_at++; _at < _text.Length; _at++)
            {
                var c = _text[_at];
                if (c == '"') { _at++; return text.ToString(); }
                if (c != '\\') { text.Append(c); continue; }
                if (++_at >= _text.Length) break;
                text.Append(ReadEscape());
            }
            throw Unexpected();
        }

        private char ReadEscape()
        {
            switch (_text[_at])
            {
                case 'n': return '\n';
                case 't': return '\t';
                case 'r': return '\r';
                case 'u' when _at + 4 < _text.Length && int.TryParse(_text.Substring(_at + 1, 4), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out var code):
                    _at += 4;
                    return (char)code;
                default: return _text[_at];
            }
        }
    }
}
