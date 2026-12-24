using System;
using System.Collections.Generic;
using System.Linq;

namespace NexaOps.Common.Wpf
{
    /// <summary>화면 배치를 적은 글(layout.txt)의 줄들. 한 줄에 <c>이름=값</c> 하나다. 모르는 줄도 지우지 않고 다시 적는다.</summary>
    public sealed class LayoutStore
    {
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>이름의 값. 없으면 null이고, null을 넣으면 줄을 뺀다.</summary>
        public string? this[string name]
        {
            get => _values.TryGetValue(name, out var value) ? value : null;
            set
            {
                if (value is null) _values.Remove(name);
                else _values[name] = value;
            }
        }

        /// <summary>적혀 있는 이름들.</summary>
        public IReadOnlyList<string> Names => _values.Keys.ToArray();

        /// <summary>제품마다 기억하는 파일(%LOCALAPPDATA%\<제품 이름>\layout.txt).</summary>
        public static string FileFor(string product) =>
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), product, "layout.txt");

        public static LayoutStore Parse(string? text)
        {
            var store = new LayoutStore();
            foreach (var line in (text ?? string.Empty).Split('\n'))
            {
                var at = line.IndexOf('=');
                if (at > 0) store[line.Substring(0, at).Trim()] = line.Substring(at + 1).Trim();
            }

            return store;
        }

        /// <summary>파일에 적을 글. 창의 칸을 먼저, 표(grid.)를 뒤에 적는다.</summary>
        public override string ToString() =>
            string.Concat(_values.OrderBy(v => v.Key.StartsWith("grid.", StringComparison.Ordinal)).ThenBy(v => v.Key, StringComparer.Ordinal).Select(v => v.Key + "=" + v.Value + "\n"));
    }
}
