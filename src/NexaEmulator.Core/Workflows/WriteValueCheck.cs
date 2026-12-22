using System;
using System.Collections.Generic;
using System.Linq;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;

namespace NexaEmulator.Workflows
{
    /// <summary>
    /// 쓸 값이 항목에 들어가는지 쓰기 전에 본다(편집기 경고). 메모리에는 쓰지 않는다.
    /// 자리표시가 든 값은 실행할 때 정해지므로 보지 않는다.
    /// </summary>
    internal static class WriteValueCheck
    {
        /// <summary>항목을 적은 값 하나. 태그 이름에 변수가 있으면 맞는 블록마다 본다. 문제가 없으면 null.</summary>
        public static string? OfItem(string tag, string? item, string value, TagCatalog catalog)
        {
            if (value.Trim().Length == 0 || !(Fixed(value) is string text)) return null;
            foreach (var block in NameTemplate.FindBlocks(tag, catalog))
            {
                var target = string.IsNullOrWhiteSpace(item) ? (block.Items.Count == 1 ? block.Items[0] : null) : block.FindItem(item!);
                if (target != null && Error(block, target, text) is string error) return block.Name + "." + target.Name + ": " + error;
            }

            return null;
        }

        /// <summary>항목을 비우고 블록 전체에 쓰는 쉼표 값. 값 수가 항목 수와 다르거나 들어가지 않는 값이 있으면 알리고, 항목별 줄로 바꾼 것을 함께 준다.</summary>
        public static IEnumerable<(string Message, IReadOnlyList<WriteEntry>? Lines)> OfBlock(string tag, string value, TagCatalog catalog)
        {
            if (value.Trim().Length == 0) yield break;
            var block = NameTemplate.FindBlocks(tag, catalog).FirstOrDefault(b => b.Items.Count > 1);
            if (block is null) yield break;
            var parts = value.Split(',');
            var lines = ToLines(block, parts);
            if (parts.Length > block.Items.Count)
            {
                yield return ("블록 " + block.Name + "의 항목은 " + block.Items.Count + "개인데 값이 " + parts.Length + "개라 실행하면 실패한다." +
                              (block.Items.Any(i => i.Representation == ItemRepresentation.A) ? " 글자 값 안의 쉼표에서도 나뉜다." : string.Empty), lines);
                yield break;
            }

            // 변수 하나에 쉼표로 이은 값이 통째로 들 수 있다.
            if (parts.Length < block.Items.Count && !HasVariable(value))
            {
                yield return ("블록 " + block.Name + "의 항목은 " + block.Items.Count + "개인데 값이 " + parts.Length + "개다. " + block.Items[parts.Length - 1].Name + "까지만 쓰고 나머지는 그대로 둔다.", lines);
                lines = null;
            }

            // 고치기는 한 번만 준다(경고마다 같은 단추가 생기지 않게).
            for (var i = 0; i < parts.Length; i++)
            {
                if (!(Fixed(parts[i]) is string text) || !(Error(block, block.Items[i], text) is string error)) continue;
                yield return (block.Name + "." + block.Items[i].Name + ": " + error, lines);
                lines = null;
            }
        }

        /// <summary>쉼표 값을 항목별 줄로. 값이 항목보다 많으면, 글자(A) 항목이 하나뿐일 때 남는 쉼표를 그 글자의 것으로 본다. 어디 것인지 모르면 null.</summary>
        private static IReadOnlyList<WriteEntry>? ToLines(PlcBlock block, IReadOnlyList<string> parts)
        {
            var values = parts.ToList();
            var extra = parts.Count - block.Items.Count;
            if (extra > 0)
            {
                var texts = block.Items.Select((item, index) => (item, index)).Where(x => x.item.Representation == ItemRepresentation.A).ToList();
                if (texts.Count != 1) return null;
                var at = texts[0].index;
                values.RemoveRange(at, extra + 1);
                values.Insert(at, string.Join(",", parts.Skip(at).Take(extra + 1)));
            }

            return values.Select((v, i) => new WriteEntry(null, block.Items[i].Name, v)).ToList();
        }

        private static string? Error(PlcBlock block, PlcItem item, string text)
        {
            try
            {
                PlcDevice.NormalizeValue(block, item, text);
                return null;
            }
            catch (FormatException ex)
            {
                return ex.Message;
            }
        }

        /// <summary>자리표시가 없는 값이면 쓸 글자({{ }}는 중괄호로). 자리표시가 있거나 틀린 글이면 null.</summary>
        private static string? Fixed(string value)
        {
            if (!ValueTemplate.HasBraces(value)) return value;
            try
            {
                var segments = ValueTemplate.Parse(value);
                return segments.Any(s => s.Placeholder != null) ? null : string.Concat(segments.Select(s => s.Literal));
            }
            catch (FormatException)
            {
                return null;
            }
        }

        private static bool HasVariable(string value)
        {
            if (!ValueTemplate.HasBraces(value)) return false;
            try
            {
                return ValueTemplate.Parse(value).Any(s => s.Placeholder != null && ValueTemplate.IsVariable(s.Placeholder.Tag));
            }
            catch (FormatException)
            {
                return true;
            }
        }
    }
}
