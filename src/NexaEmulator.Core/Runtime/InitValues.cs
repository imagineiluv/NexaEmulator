using System;
using System.Collections.Generic;
using System.Linq;
using NexaEmulator.Tags;

namespace NexaEmulator.Runtime
{
    /// <summary>IOConfig 초기값이나 메모리 상태 파일을 쓴 결과.</summary>
    public sealed class WriteReport
    {
        public static WriteReport None { get; } = new WriteReport(Array.Empty<string>(), Array.Empty<string>());

        public WriteReport(IReadOnlyList<string> written, IReadOnlyList<string> problems)
        {
            Written = written ?? throw new ArgumentNullException(nameof(written));
            Problems = problems ?? throw new ArgumentNullException(nameof(problems));
        }

        /// <summary>쓴 것(초기값은 IOName, 메모리 상태는 블록 이름).</summary>
        public IReadOnlyList<string> Written { get; }

        /// <summary>쓰지 못한 것과 그 이유(한 줄씩).</summary>
        public IReadOnlyList<string> Problems { get; }
    }

    /// <summary>
    /// IOConfig.json의 initValue(IO 태그의 시작 값)를 장치 메모리에 쓴다. 값은 클라이언트처럼 블록의 항목 값을
    /// 쉼표로 이은 것이다(예: <c>0,,0</c>). 값이 항목보다 적으면 남은 항목은 그대로 둔다. 비어 있으면 쓰지 않는다.
    /// 같은 블록을 가리키는 IO 태그가 여럿이면 IOConfig 순서대로 쓴다(뒤의 것이 남는다).
    /// </summary>
    public static class InitValues
    {
        /// <summary>쓸 초기값이 있는 IO 태그.</summary>
        public static IEnumerable<IoTag> Find(TagCatalog catalog) =>
            (catalog ?? throw new ArgumentNullException(nameof(catalog))).IoTags.Where(t => !string.IsNullOrWhiteSpace(t.InitValue));

        /// <summary>메모리에 쓰지 않고 형식만 본다. 틀린 초기값마다 한 줄.</summary>
        public static IReadOnlyList<string> Check(TagCatalog catalog)
        {
            var problems = new List<string>();
            foreach (var tag in Find(catalog))
            {
                var problem = CheckValues(catalog, tag, out _, out _);
                if (problem != null) problems.Add(Describe(tag, problem));
            }

            return problems;
        }

        /// <summary>
        /// 초기값을 메모리 상태로 옮긴다. 초기값이 있는 블록과 값이 있는 항목만 담으므로, 파일로 저장해 띄울 때 불러오면
        /// <see cref="Write"/>와 같은 값을 쓴다. 틀린 초기값은 건너뛰고 <paramref name="problems"/>에 남긴다.
        /// </summary>
        public static MemorySnapshot ToSnapshot(string device, TagCatalog catalog, ICollection<string> problems)
        {
            if (problems is null) throw new ArgumentNullException(nameof(problems));
            var values = new Dictionary<PlcBlock, string?[]>();
            foreach (var tag in Find(catalog))
            {
                var problem = CheckValues(catalog, tag, out var block, out var written);
                // 상태 파일은 항목을 이름으로 찾으므로 같은 이름이 둘이면 뒤의 항목을 적을 수 없다.
                var twice = problem is null ? block!.Items.Take(written!.Length).GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) : null;
                if (twice != null) problem = "블록 " + block!.Name + "에 항목 이름 " + twice.Key + "이 둘 이상이라 파일에 적지 못한다.";
                if (problem != null)
                {
                    problems.Add(Describe(tag, problem));
                    continue;
                }

                if (!values.TryGetValue(block!, out var items)) values.Add(block!, items = new string?[block!.Items.Count]);
                written!.CopyTo(items, 0);
            }

            var blocks = catalog.Blocks.Where(values.ContainsKey).Select(b => new SnapshotBlock(b.Name, b.Address, null, null,
                b.Items.Zip(values[b], (item, value) => new KeyValuePair<string, string?>(item.Name, value)).Where(p => p.Value != null)
                    .Select(p => new KeyValuePair<string, string>(p.Key, p.Value!)).ToList()));
            return new MemorySnapshot(device, DateTimeOffset.Now, blocks.ToList());
        }

        /// <summary>
        /// 초기값을 장치 메모리에 쓴다(쓴 쪽은 에뮬레이터). 틀린 초기값은 건너뛰고 <see cref="WriteReport.Problems"/>에 남긴다.
        /// 클라이언트가 붙기 전에 쓰려면 장치를 시작하기 전에 부른다.
        /// </summary>
        public static WriteReport Write(PlcDevice device)
        {
            if (device is null) throw new ArgumentNullException(nameof(device));
            var written = new List<string>();
            var problems = new List<string>();
            foreach (var tag in Find(device.Catalog))
            {
                var problem = Plan(device.Catalog, tag, out var block, out _);
                if (problem is null)
                {
                    try
                    {
                        device.WriteBlock(block!, tag.InitValue!);
                        written.Add(tag.IoName);
                        continue;
                    }
                    catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException)
                    {
                        problem = ex.Message;
                    }
                }

                problems.Add(Describe(tag, problem));
            }

            return new WriteReport(written, problems);
        }

        /// <summary>블록을 찾고 값의 수와 형식을 본다. 쓸 수 있으면 null.</summary>
        private static string? CheckValues(TagCatalog catalog, IoTag tag, out PlcBlock? block, out string[]? values)
        {
            var problem = Plan(catalog, tag, out block, out values);
            if (problem != null) return problem;
            try
            {
                for (var i = 0; i < values!.Length; i++) PlcDevice.CheckValue(block!, block!.Items[i], values[i]);
                return null;
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException)
            {
                return ex.Message;
            }
        }

        private static string? Plan(TagCatalog catalog, IoTag tag, out PlcBlock? block, out string[]? values)
        {
            values = null;
            block = catalog.Blocks.FirstOrDefault(b => string.Equals(b.Name, tag.BlockName, StringComparison.OrdinalIgnoreCase));
            if (block is null) return "MAP에 블록 " + tag.BlockName + "이 없다.";
            values = tag.InitValue!.Split(',');
            return values.Length > block.Items.Count
                ? "블록 " + block.Name + "의 항목은 " + block.Items.Count + "개인데 값이 " + values.Length + "개다."
                : null;
        }

        private static string Describe(IoTag tag, string problem) =>
            "IOConfig 초기값 " + tag.IoName + " '" + tag.InitValue + "': " + problem;
    }
}
