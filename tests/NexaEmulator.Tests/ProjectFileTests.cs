using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>
    /// 프로젝트는 예전 형식(non-SDK)으로 둔다. 그래야 Visual Studio 2019가 .NET SDK 없이 연다.
    /// 예전 형식은 적힌 파일만 컴파일하므로, VS 밖에서 추가한 .cs 파일이 조용히 빠지지 않게 확인한다.
    /// </summary>
    public class ProjectFileTests
    {
        private static readonly XNamespace Ms = "http://schemas.microsoft.com/developer/msbuild/2003";

        public static IEnumerable<object[]> Projects() => SolutionProjects().Select(p => new object[] { p });

        private static IEnumerable<string> SolutionProjects() =>
            File.ReadAllLines(Path.Combine(TestSupport.RepoRoot(), "NexaOps.Simulator.sln"))
                .Where(l => l.StartsWith("Project(", StringComparison.Ordinal))
                .Select(l => l.Split(',')[1].Trim().Trim('"'))
                .Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p, StringComparer.Ordinal);

        [Fact]
        public void Solution_contains_every_project()
        {
            var root = TestSupport.RepoRoot();
            var onDisk = new[] { "src", "tests" }
                .Where(d => Directory.Exists(Path.Combine(root, d)))
                .SelectMany(d => Directory.GetFiles(Path.Combine(root, d), "*.csproj", SearchOption.AllDirectories))
                .Select(f => f.Substring(root.Length + 1))
                .OrderBy(p => p, StringComparer.Ordinal);
            Assert.Equal(onDisk, SolutionProjects());
        }

        [Theory]
        [MemberData(nameof(Projects))]
        public void Project_is_classic_and_targets_net48_with_csharp9(string project)
        {
            var root = XDocument.Load(Path.Combine(TestSupport.RepoRoot(), project)).Root!;
            Assert.Null(root.Attribute("Sdk"));
            Assert.Equal(Ms, root.Name.Namespace);
            Assert.Equal("v4.8", (string?)root.Descendants(Ms + "TargetFrameworkVersion").Single());
            Assert.DoesNotContain(root.Descendants(Ms + "LangVersion"), e => e.Value != "9.0");
        }

        [Theory]
        [MemberData(nameof(Projects))]
        public void Project_compiles_every_source_file_in_its_folder(string project)
        {
            var path = Path.Combine(TestSupport.RepoRoot(), project);
            var dir = Path.GetDirectoryName(path)!;
            var listed = XDocument.Load(path).Descendants(Ms + "Compile")
                .Select(c => Path.GetFullPath(Path.Combine(dir, (string)c.Attribute("Include")!)))
                .ToList();
            var onDisk = Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Substring(dir.Length).StartsWith(@"\bin\", StringComparison.OrdinalIgnoreCase) &&
                            !f.Substring(dir.Length).StartsWith(@"\obj\", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFullPath)
                .ToList();

            Assert.Empty(onDisk.Except(listed, StringComparer.OrdinalIgnoreCase));
            Assert.All(listed, f => Assert.True(File.Exists(f), f + " 없음"));
        }

        [Theory]
        [MemberData(nameof(Projects))]
        public void Project_has_a_lock_file_with_its_package_versions(string project)
        {
            var path = Path.Combine(TestSupport.RepoRoot(), project);
            var lockFile = Path.Combine(Path.GetDirectoryName(path)!, "packages.lock.json");
            Assert.True(File.Exists(lockFile), "packages.lock.json이 없다. 한 번 복원해 만들고 함께 커밋한다: " + lockFile);
            var text = File.ReadAllText(lockFile);
            foreach (var package in XDocument.Load(path).Descendants(Ms + "PackageReference"))
            {
                var name = (string)package.Attribute("Include")!;
                var version = (string)package.Attribute("Version")!;
                // 잠금 파일은 바로 참조한 패키지를 "requested": "[버전, )"로 적는다.
                var entry = "\"" + name + "\": {";
                var at = text.IndexOf(entry, StringComparison.Ordinal);
                Assert.True(at >= 0, name + "이 잠금 파일에 없다. 복원해 잠금 파일을 새로 만든다.");
                var next = text.IndexOf('}', at);
                Assert.Contains("\"requested\": \"[" + version + ", )\"", text.Substring(at, next - at));
            }
        }

        [Fact]
        public void Lib_dlls_match_the_hashes_in_their_readme()
        {
            var root = TestSupport.RepoRoot();
            var readme = File.ReadAllText(Path.Combine(root, "lib", "README.md"));
            foreach (var dll in Directory.GetFiles(Path.Combine(root, "lib"), "*.dll", SearchOption.AllDirectories))
            {
                using var sha = System.Security.Cryptography.SHA256.Create();
                using var stream = File.OpenRead(dll);
                var hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
                Assert.True(readme.Contains(hash), Path.GetFileName(dll) + "의 SHA-256 " + hash + "이 lib\\README.md에 없다.");
            }
        }

        [Theory]
        [InlineData("MCProtocolTestSet", 2)]
        [InlineData("QoderSecs", 1)]
        public void Tool_files_match_the_hashes_in_their_readme(string tool, int count)
        {
            var folder = Path.Combine(TestSupport.RepoRoot(), "tools", tool);
            var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
            Assert.True(File.Exists(Path.Combine(folder, "LICENSE.txt")), "MIT 라이선스 파일이 실행 파일 옆에 있어야 한다.");
            var files = Directory.GetFiles(folder).Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".config", StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.Equal(count, files.Count);
            foreach (var file in files)
            {
                using var sha = System.Security.Cryptography.SHA256.Create();
                using var stream = File.OpenRead(file);
                var hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
                Assert.True(readme.Contains(hash), Path.GetFileName(file) + "의 SHA-256 " + hash + "이 tools\\" + tool + "\\README.md에 없다.");
            }
        }
    }
}
