using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace NexaOps.Common
{
    /// <summary>기대 파일 경로 풀기: 파일 이름의 * ?와 맨 끝 폴더 **(하위 폴더까지)를 파일 목록으로 바꾼다.</summary>
    public static class ExpectationPaths
    {
        /// <summary>폴더 자리에 적는 "하위 폴더까지"(예: <c>**/*.expect.yaml</c>). 맨 끝 폴더로만 쓴다.</summary>
        public const string AnyDepth = "**";

        /// <summary>파일 이름에 * ?가 있거나 맨 끝 폴더가 <see cref="AnyDepth"/>인지(여러 기대 파일을 고르는 꼴인지).</summary>
        public static bool IsPattern(string path) =>
            !string.IsNullOrEmpty(path) && (System.IO.Path.GetFileName(path).IndexOfAny(new[] { '*', '?' }) >= 0 || IsDeep(path, out _));

        /// <summary>맨 끝 폴더가 <see cref="AnyDepth"/>인지. 그러면 <paramref name="baseFolder"/>는 그 앞까지(끝의 나눔표 포함, 없으면 빈 글).</summary>
        private static bool IsDeep(string path, out string baseFolder)
        {
            var name = System.IO.Path.GetFileName(path);
            var folder = path.Substring(0, path.Length - name.Length).TrimEnd('\\', '/');
            baseFolder = folder;
            if (!(folder == AnyDepth || folder.EndsWith("\\" + AnyDepth, StringComparison.Ordinal) || folder.EndsWith("/" + AnyDepth, StringComparison.Ordinal))) return false;
            baseFolder = folder.Substring(0, folder.Length - AnyDepth.Length);
            return true;
        }

        /// <summary>
        /// <see cref="System.IO.Path.GetFullPath(string)"/>와 같되 파일 이름의 * ?와 맨 끝 폴더 <see cref="AnyDepth"/>는 그대로 둔다
        /// (.NET Framework의 GetFullPath는 * ?를 받지 않는다). 그 밖의 폴더 이름의 * ?는 <see cref="ArgumentException"/>.
        /// </summary>
        public static string FullPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("기대 파일 경로가 비었다.", nameof(path));
            if (!IsPattern(path)) return System.IO.Path.GetFullPath(path);
            var name = System.IO.Path.GetFileName(path);
            var deep = IsDeep(path, out var folderPart);
            if (!deep) folderPart = path.Substring(0, path.Length - name.Length);
            if (folderPart.IndexOfAny(new[] { '*', '?' }) >= 0)
                throw new ArgumentException("* ?는 파일 이름에만 쓴다(폴더는 하나로 적고, 하위 폴더까지 보려면 맨 끝 폴더를 " + AnyDepth + "로 적는다): " + path);
            var folder = System.IO.Path.GetFullPath(folderPart.Length == 0 ? "." : folderPart);
            return deep ? System.IO.Path.Combine(folder, AnyDepth, name) : System.IO.Path.Combine(folder, name);
        }

        /// <summary>
        /// 기대 파일 경로를 파일 목록으로 푼다. 파일 이름에 * ?가 있으면 그 폴더 바로 안에서 맞는 파일을 이름 순으로(하위 폴더는 보지 않는다),
        /// 맨 끝 폴더가 <see cref="AnyDepth"/>면(<c>**/*.expect.yaml</c>) 그 앞 폴더와 하위 폴더 모두에서(그 폴더 것 먼저, 하위 폴더는 이름 순으로;
        /// .으로 시작하는 숨은 폴더와 다른 설정 파일이 있는 폴더는 빼고: <see cref="OtherSetup"/>), 없으면 그 파일 하나(없는 파일도 그대로 돌려준다: 읽을 때 오류가 난다).
        /// 그 밖의 폴더 이름의 * ?는 <see cref="ArgumentException"/>, 폴더가 없으면 <see cref="DirectoryNotFoundException"/>.
        /// </summary>
        public static IReadOnlyList<string> Resolve(string path)
        {
            var full = FullPath(path);
            if (!IsPattern(full)) return new[] { full };
            var name = System.IO.Path.GetFileName(full);
            var deep = IsDeep(full, out var baseFolder);
            var folder = deep ? System.IO.Path.GetFullPath(baseFolder) : System.IO.Path.GetDirectoryName(full)!;
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("폴더가 없다: " + folder);

            // Directory.GetFiles의 패턴은 확장자 세 글자일 때 더 긴 확장자까지 맞추므로 이름은 직접 맞춘다.
            var match = new Regex("^" + Regex.Escape(name).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return FilesIn(folder, deep).Where(file => match.IsMatch(System.IO.Path.GetFileName(file))).ToList();
        }

        /// <summary>폴더 바로 안의 파일(이름 순), <paramref name="deep"/>이면 이어서 하위 폴더의 것(폴더 이름 순, <see cref="OtherSetup"/>인 폴더는 빼고).</summary>
        private static IEnumerable<string> FilesIn(string folder, bool deep)
        {
            foreach (var file in Directory.EnumerateFiles(folder).OrderBy(f => System.IO.Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
                yield return file;
            if (!deep) yield break;
            foreach (var sub in Directory.EnumerateDirectories(folder).OrderBy(d => System.IO.Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
            {
                if (OtherSetup(sub)) continue;
                foreach (var file in FilesIn(sub, true)) yield return file;
            }
        }

        /// <summary>
        /// 하위 폴더까지 찾을 때 들어가지 않는 폴더: .으로 시작하는 숨은 폴더(.git, .nexacoder), 그리고 기대 파일이 아닌 .yaml·.yml이 있는 폴더.
        /// 그런 폴더는 다른 설비의 설정 폴더로 본다(샘플의 scenario처럼): 그 기대 파일은 그 설정의 장치를 쓴다.
        /// </summary>
        private static bool OtherSetup(string folder)
        {
            if (System.IO.Path.GetFileName(folder).StartsWith(".", StringComparison.Ordinal)) return true;
            return Directory.EnumerateFiles(folder).Select(f => System.IO.Path.GetFileName(f)).Any(name =>
                (name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)) &&
                !name.EndsWith(".expect.yaml", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".expect.yml", StringComparison.OrdinalIgnoreCase));
        }
    }
}
