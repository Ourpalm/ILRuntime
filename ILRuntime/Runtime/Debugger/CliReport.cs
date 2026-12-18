using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace ILRuntime.Runtime.Debugger
{
    // One instance per invocation, passed directly to the generated Run method.
    public sealed class CliReport
    {
        readonly StringBuilder records = new StringBuilder();
        readonly Thread owner = Thread.CurrentThread;
        int bytes = 2; // []
        internal bool Exceeded { get; private set; }
        internal bool Closed;
        internal string Output => "[" + records + "]";
        internal CliReport() { }

        static string Quote(string value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            var s = new StringBuilder("\"");
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': s.Append("\\\""); break;
                    case '\\': s.Append("\\\\"); break;
                    case '\n': s.Append("\\n"); break;
                    case '\r': s.Append("\\r"); break;
                    case '\t': s.Append("\\t"); break;
                    case '\b': s.Append("\\b"); break;
                    case '\f': s.Append("\\f"); break;
                    default:
                        if (char.IsSurrogate(c) || char.IsControl(c) || c == '\u2028' || c == '\u2029')
                            s.Append("\\u").Append(((int)c).ToString("X4"));
                        else s.Append(c);
                        break;
                }
            }
            return s.Append('"').ToString();
        }

        void Append(string record)
        {
            if (Closed || Thread.CurrentThread != owner) throw new InvalidOperationException("Report is outside its invocation.");
            int size = Encoding.UTF8.GetByteCount(record) + (records.Length == 0 ? 0 : 1);
            if (Exceeded || size > 65536 - bytes)
            {
                Exceeded = true;
                throw new InvalidOperationException("Report exceeds 64 KiB.");
            }
            if (records.Length != 0) records.Append(',');
            records.Append(record);
            bytes += size;
        }

        public void WriteLine(string text) => Append("{\"kind\":\"text\",\"text\":" + Quote(text) + "}");

        public void Row(params (string name, object value)[] fields)
        {
            var names = new HashSet<string>();
            var row = new StringBuilder("{\"kind\":\"row\",\"fields\":{");
            foreach (var field in fields)
            {
                if (names.Count > 0) row.Append(',');
                if (!names.Add(field.name)) throw new ArgumentException("Duplicate report field " + field.name);
                row.Append(Quote(field.name)).Append(':');
                switch (field.value)
                {
                    case null: row.Append("null"); break;
                    case string text: row.Append(Quote(text)); break;
                    case bool flag: row.Append(flag ? "true" : "false"); break;
                    case int number: row.Append(number.ToString(CultureInfo.InvariantCulture)); break;
                    default: throw new ArgumentException("Report fields require null, string, bool or Int32.");
                }
            }
            Append(row.Append("}}").ToString());
        }
    }
}
