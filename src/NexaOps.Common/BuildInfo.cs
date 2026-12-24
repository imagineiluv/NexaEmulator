using System;
using System.Reflection;

namespace NexaOps.Common
{
    /// <summary>
    /// 이 빌드의 버전과 커밋. 빌드가 Directory.Build.props의 NexaVersion과 git 커밋으로
    /// AssemblyInformationalVersion("0.1.0+abc1234", 커밋 안 한 변경이 있으면 "+abc1234.dirty")을 만든다.
    /// 커밋을 모르고 빌드했으면(압축 파일로 받은 소스) 버전만 있다.
    /// </summary>
    public static class BuildInfo
    {
        private const string DirtySuffix = ".dirty";

        static BuildInfo()
        {
            var informational = typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            Informational = string.IsNullOrWhiteSpace(informational)
                ? typeof(BuildInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0"
                : informational!.Trim();
            (Version, Commit, Dirty) = Split(Informational);
        }

        /// <summary>어셈블리에 적힌 그대로(예: 0.1.0+abc1234).</summary>
        public static string Informational { get; }

        /// <summary>제품 버전(예: 0.1.0).</summary>
        public static string Version { get; }

        /// <summary>커밋 7자리. 모르면 null.</summary>
        public static string? Commit { get; }

        /// <summary>커밋 안 한 변경이 있는 소스로 빌드했다.</summary>
        public static bool Dirty { get; }

        /// <summary>화면·기록에 보일 글. 예: "0.1.0 (abc1234)", "0.1.0 (abc1234, 커밋 안 한 변경 포함)", "0.1.0 (커밋 모름)".</summary>
        public static string Display => Format(Version, Commit, Dirty);

        /// <summary>제품 이름을 붙인 한 줄. 예: "NexaEmulator 0.1.0 (abc1234)".</summary>
        public static string ProductLine(string product) => product + " " + Display;

        public static (string Version, string? Commit, bool Dirty) Split(string informational)
        {
            if (informational is null) throw new ArgumentNullException(nameof(informational));
            var plus = informational.IndexOf('+');
            if (plus < 0) return (informational, null, false);
            var version = informational.Substring(0, plus);
            var commit = informational.Substring(plus + 1);
            var dirty = commit.EndsWith(DirtySuffix, StringComparison.OrdinalIgnoreCase);
            if (dirty) commit = commit.Substring(0, commit.Length - DirtySuffix.Length);
            return (version, commit.Length == 0 ? null : commit, dirty);
        }

        public static string Format(string version, string? commit, bool dirty) =>
            version + (commit is null ? " (커밋 모름)" : " (" + commit + (dirty ? ", 커밋 안 한 변경 포함" : string.Empty) + ")");
    }
}
