using System;
using System.IO;
using System.Text;

namespace NexaEmulator.Configuration
{
    /// <summary>
    /// 파일을 통째로 바꿔 쓴다. 같은 폴더의 임시 파일에 다 쓴 뒤 바꿔치기하므로, 쓰는 도중에 꺼지거나 디스크가 차도
    /// 반쯤 쓴 파일이 남지 않는다(앞 내용이 그대로 남는다).
    /// </summary>
    public static class AtomicFile
    {
        public static void WriteAllText(string path, string text, Encoding encoding)
        {
            if (text is null) throw new ArgumentNullException(nameof(text));
            if (encoding is null) throw new ArgumentNullException(nameof(encoding));
            var preamble = encoding.GetPreamble();
            var body = encoding.GetBytes(text);
            var bytes = new byte[preamble.Length + body.Length];
            Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
            Buffer.BlockCopy(body, 0, bytes, preamble.Length, body.Length);
            WriteAllBytes(path, bytes);
        }

        public static void WriteAllBytes(string path, byte[] bytes)
        {
            if (path is null) throw new ArgumentNullException(nameof(path));
            if (bytes is null) throw new ArgumentNullException(nameof(bytes));
            var full = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(directory)) throw new IOException("폴더를 알 수 없는 경로다: " + path);
            Directory.CreateDirectory(directory);

            // 점으로 시작하고 .tmp로 끝나 *.workflow·*.yaml 찾기에 걸리지 않는다.
            var temp = Path.Combine(directory, "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                if (File.Exists(full))
                {
                    try
                    {
                        File.Replace(temp, full, null, true);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        // 바꿔치기를 못 하는 파일 시스템(일부 네트워크 드라이브)에서는 덮어쓴다.
                        File.Copy(temp, full, true);
                    }
                }
                else
                {
                    File.Move(temp, full);
                }
            }
            finally
            {
                TryDelete(temp);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
