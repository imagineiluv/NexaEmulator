using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NexaEmulator.Desktop;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>Windows가 프로그램을 보일 때 쓰는 것: 파일 설명과 아이콘의 크기들.</summary>
    public class ProgramInfoTests
    {
        /// <summary>비어 있으면 작업 관리자나 방화벽 물음에서 무슨 프로그램인지 알기 어렵다.</summary>
        [Fact]
        public void Program_file_has_a_description()
        {
            var info = FileVersionInfo.GetVersionInfo(typeof(App).Assembly.Location);
            Assert.Equal(("NexaEmulator", "NexaEmulator"), (info.FileDescription, info.ProductName));
        }

        /// <summary>없는 크기는 Windows가 다른 크기를 늘리거나 줄여 써서 흐려진다. 24px은 Windows 11 작업 표시줄이 쓴다.</summary>
        [Fact]
        public void Icon_has_every_size_windows_asks_for()
        {
            var bytes = File.ReadAllBytes(Path.Combine(TestSupport.RepoRoot(), "src", "NexaEmulator.Desktop", "Assets", "NexaEmulator.ico"));
            var sizes = new List<int>();
            for (var i = 0; i < BitConverter.ToUInt16(bytes, 4); i++)
            {
                var entry = 6 + 16 * i;
                sizes.Add(bytes[entry] == 0 ? 256 : bytes[entry]);
                Assert.Equal(bytes[entry], bytes[entry + 1]);
                Assert.True(BitConverter.ToInt32(bytes, entry + 12) + BitConverter.ToInt32(bytes, entry + 8) <= bytes.Length, sizes[i] + "px 그림이 잘렸다");
            }

            Assert.Equal(new[] { 16, 20, 24, 32, 40, 48, 64, 256 }, sizes);
        }
    }
}
