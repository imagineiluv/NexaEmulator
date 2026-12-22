using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace NexaEmulator.Runtime
{
    /// <summary>
    /// 같은 설정 파일로 콘솔 모드나 화면을 두 번 띄우지 않게 막는다. 설정 파일의 전체 경로로 이름을 지은 시스템 전체(Global) 세마포어를 잡는다.
    /// 세마포어는 스레드에 묶이지 않아 async 흐름 어디서 놓아도 되고, 프로세스가 죽으면 핸들과 함께 사라진다.
    /// </summary>
    public sealed class InstanceGuard : IDisposable
    {
        private Semaphore? _semaphore;

        private InstanceGuard(Semaphore semaphore, string name)
        {
            _semaphore = semaphore;
            Name = name;
        }

        /// <summary>잡은 세마포어 이름.</summary>
        public string Name { get; }

        /// <summary>설정 파일마다 다른 이름(대소문자를 가리지 않는 전체 경로의 FNV-1a 64비트).</summary>
        public static string NameFor(string settingsPath)
        {
            var key = Path.GetFullPath(settingsPath).ToUpperInvariant();
            var hash = 14695981039346656037UL;
            foreach (var b in Encoding.UTF8.GetBytes(key))
            {
                hash ^= b;
                hash *= 1099511628211UL;
            }

            return "NexaEmulator.Console." + hash.ToString("X16", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 잡는다. 이미 다른 프로세스(서비스로 도는 것 포함)가 잡고 있으면 null과 그 까닭.
        /// </summary>
        public static InstanceGuard? TryAcquire(string settingsPath, out string? busy)
        {
            var name = NameFor(settingsPath);
            busy = null;
            foreach (var scope in new[] { "Global\\", "Local\\" })
            {
                Semaphore semaphore;
                try
                {
                    semaphore = new Semaphore(1, 1, scope + name);
                }
                catch (UnauthorizedAccessException)
                {
                    // 다른 계정(예: 서비스의 LocalService)이 만든 것을 열 권한이 없다. 그쪽이 돌고 있다.
                    busy = "다른 계정(서비스 등)에서 같은 설정 파일로 돌고 있다.";
                    return null;
                }
                catch (IOException) when (scope == "Global\\")
                {
                    continue;
                }

                if (semaphore.WaitOne(0)) return new InstanceGuard(semaphore, scope + name);
                semaphore.Dispose();
                busy = "같은 설정 파일로 이미 돌고 있다.";
                return null;
            }

            busy = "실행 중 표시를 만들지 못했다.";
            return null;
        }

        public void Dispose()
        {
            var semaphore = Interlocked.Exchange(ref _semaphore, null);
            if (semaphore is null) return;
            try
            {
                semaphore.Release();
            }
            catch (SemaphoreFullException)
            {
                // 이미 놓았다.
            }

            semaphore.Dispose();
        }
    }
}
