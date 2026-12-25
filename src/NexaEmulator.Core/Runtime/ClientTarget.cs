using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace NexaEmulator.Runtime
{
    /// <summary>클라이언트로 붙을 곳(호스트:포트).</summary>
    public sealed class ClientTarget
    {
        public ClientTarget(string host, int port)
        {
            Host = host;
            Port = port;
        }

        public string Host { get; }

        public int Port { get; }

        /// <summary>"127.0.0.1:5000" 꼴. 이 PC가 아닌 곳에 쓰기 전에 사용자가 이대로 입력해 확인한다.</summary>
        public string Address => Host + ":" + Port.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// 이 PC의 루프백 주소인지. 다른 이름은 어디로 갈지 모르므로 이 PC로 보지 않는다(이 PC의 LAN 주소도 마찬가지다).
        /// localhost도 hosts 파일로 바꿀 수 있어 실제 주소를 본다.
        /// </summary>
        public bool IsThisPc
        {
            get
            {
                if (IPAddress.TryParse(Host, out var address)) return IPAddress.IsLoopback(address);
                if (!string.Equals(Host, "localhost", StringComparison.OrdinalIgnoreCase)) return false;
                try
                {
                    var addresses = Dns.GetHostAddresses(Host);
                    return addresses.Length > 0 && addresses.All(IPAddress.IsLoopback);
                }
                catch (SocketException)
                {
                    return false;
                }
            }
        }

        /// <summary>"127.0.0.1:5000" 꼴을 읽는다. 틀리면 <see cref="ArgumentException"/>.</summary>
        public static ClientTarget Parse(string text, string option)
        {
            var s = (text ?? string.Empty).Trim();
            var colon = s.LastIndexOf(':');
            if (colon <= 0 || !int.TryParse(s.Substring(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port < 1 || port > 65535)
                throw new ArgumentException(option + " '" + text + "'는 호스트:포트가 아니다(예: 127.0.0.1:5000).");
            return new ClientTarget(s.Substring(0, colon), port);
        }

        /// <summary>
        /// 쓰기를 보내기 바로 전에 부른다. 이 PC가 아닌데 사용자가 그 주소를 확인하지 않았으면 <see cref="InvalidOperationException"/>.
        /// 부르는 쪽이 확인을 잊어도 쓰기가 나가지 않게 한다.
        /// </summary>
        /// <param name="confirmed">사용자가 직접 입력해 확인한 주소.</param>
        internal static void EnsureWritable(string host, int port, string? confirmed)
        {
            var target = new ClientTarget(host, port);
            if (!target.IsThisPc && !target.Matches(confirmed))
                throw new InvalidOperationException("이 PC가 아닌 대상이다: " + target.Address + ". 사용자가 주소를 확인하지 않아 쓰기를 보내지 않는다.");
        }

        /// <summary>
        /// 이 PC면 묻지 않는다. 아니면 대상 주소를 그대로 입력하게 하고, 다르게 입력하거나 입력받을 수 없으면 false.
        /// </summary>
        /// <param name="what">무엇을 보내려는지(예: "쓰기 12개").</param>
        /// <param name="readLine">사람의 입력 한 줄. 입력받을 콘솔이 없으면 null.</param>
        internal async Task<bool> ConfirmWritesAsync(string what, Func<string?>? readLine, TextWriter output, CancellationToken stop)
        {
            if (IsThisPc) return true;
            output.WriteLine("주의: 이 PC가 아닌 대상이다: " + Address + ". 실제 PLC면 " + what + "로 설비가 움직일 수 있다.");
            if (readLine is null)
            {
                output.WriteLine("보내지 않았다. 이 PC가 아닌 곳에 쓰려면 사람이 콘솔 창에서 띄워 주소를 입력해야 한다(파이프로 넘긴 입력은 받지 않는다).");
                return false;
            }

            output.Write("보내려면 대상 주소를 그대로 입력한다(그만두려면 Enter만): ");
            output.Flush();
            var reading = Task.Run(readLine);
            await Task.WhenAny(reading, Task.Delay(Timeout.Infinite, stop)).ConfigureAwait(false);
            if (stop.IsCancellationRequested)
            {
                output.WriteLine();
                output.WriteLine("보내지 않았다.");
                return false;
            }

            if (Matches(await reading.ConfigureAwait(false))) return true;
            output.WriteLine("입력한 주소가 대상(" + Address + ")과 달라 보내지 않았다.");
            return false;
        }

        private bool Matches(string? text) => string.Equals(text?.Trim(), Address, StringComparison.OrdinalIgnoreCase);
    }
}
