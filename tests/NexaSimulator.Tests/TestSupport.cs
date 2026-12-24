using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NexaSimulator.Tests
{
    internal static class TestSupport
    {
        public static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "NexaOps.Simulator.sln"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("NexaOps.Simulator.sln을 찾지 못했다.");
        }

        public static string Sample(params string[] parts) => Path.Combine(new[] { RepoRoot(), "samples" }.Concat(parts).ToArray());

        /// <summary>조건이 참이 될 때까지 기다린다. 시간이 지나면 실패.</summary>
        public static async Task EventuallyAsync(Func<bool> condition, string because, int timeoutMs = 5000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                if (condition()) return;
                await Task.Delay(20).ConfigureAwait(false);
            }

            Assert.True(condition(), because);
        }

        public static async Task<T> EventuallyAsync<T>(Func<Task<T>> read, Func<T, bool> accept, string because, int timeoutMs = 5000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            T value;
            do
            {
                value = await read().ConfigureAwait(false);
                if (accept(value)) return value;
                await Task.Delay(20).ConfigureAwait(false);
            }
            while (DateTime.UtcNow < deadline);

            Assert.True(accept(value), because + " (마지막 값: " + value + ")");
            return value;
        }
    }
}
