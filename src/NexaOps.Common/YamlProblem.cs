using System;
using System.IO;
using System.Text.RegularExpressions;
using YamlDotNet.Core;

namespace NexaOps.Common
{
    /// <summary>YAML 읽기 오류를 한국어로 풀어 쓴다(모르는 키, 값 모양, 이스케이프). 설정 파일과 기대 파일이 쓴다.</summary>
    public static class YamlProblem
    {
        public static string Describe(YamlException ex, string yaml)
        {
            var unknown = Regex.Match(ex.Message, "Property '([^']+)' not found on type");
            if (unknown.Success) return "모르는 키 '" + unknown.Groups[1].Value + "'다(키는 대소문자까지 맞아야 한다).";
            Exception inner = ex;
            while (inner.InnerException != null) inner = inner.InnerException;
            if (inner is InvalidDataException) return inner.Message;
            if (inner is MissingMethodException) return "값 한 줄을 적을 자리에 하위 항목(키: 값)이 있다.";
            var expected = Regex.Match(inner.Message, "Expected '(\\w+)', got '(\\w+)'");
            if (expected.Success && ShapeName(expected.Groups[1].Value) is { } wanted && ShapeName(expected.Groups[2].Value) is { } given)
                return wanted + "을 적을 자리에 " + given + "이 있다.";
            if (inner is FormatException || inner is OverflowException)
                return "값 '" + TextAt(yaml, ex.Start, ex.End) + "'를 읽지 못했다(port는 숫자, enabled는 true/false).";
            if (inner.Message.Contains("unknown escape character"))
                return "큰따옴표 안의 \\를 이스케이프 문자로 읽었다. 경로는 따옴표 없이 적거나 작은따옴표로 감싼다.";
            return "YAML 문법 오류 — " + inner.Message;
        }

        private static string? ShapeName(string parsingEvent) => parsingEvent switch
        {
            "Scalar" => "값",
            "MappingStart" => "하위 항목(키: 값)",
            "SequenceStart" => "목록(- 로 시작하는 줄들)",
            _ => null,
        };

        private static string TextAt(string yaml, Mark start, Mark end)
        {
            var lines = yaml.Replace("\r\n", "\n").Split('\n');
            if (start.Line < 1 || start.Line > lines.Length) return string.Empty;
            var line = lines[(int)start.Line - 1];
            var from = (int)Math.Min(Math.Max(start.Column - 1, 0), line.Length);
            var to = end.Line == start.Line ? (int)Math.Min(Math.Max(end.Column - 1, from), line.Length) : line.Length;
            return line.Substring(from, to - from).Trim();
        }
    }
}
