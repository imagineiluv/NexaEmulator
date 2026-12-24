using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaOps.Common;

[assembly: AssemblyTitle("NexaEmulator.Console")]
[assembly: AssemblyDescription("설비 쪽 PLC 에뮬레이터 콘솔 모드: 창 없이 설정 파일의 장치를 띄운다")]
[assembly: ComVisible(false)]

namespace NexaEmulator.ConsoleHost
{
    /// <summary>
    /// 창 없이 띄운다. 인자를 읽고 Ctrl+C·창 닫기를 받아 <see cref="HeadlessRunner"/>에 멈추라고 알리는 일만 한다.
    /// </summary>
    internal static class Program
    {
        private const int CtrlC = 0;
        private const int CtrlBreak = 1;
        private const int CtrlClose = 2;
        private const int CtrlLogoff = 5;
        private const int CtrlShutdown = 6;

        private static readonly CancellationTokenSource Stop = new CancellationTokenSource();
        private static readonly ManualResetEventSlim Finished = new ManualResetEventSlim();

        // 네이티브 쪽이 붙잡고 있으므로 가비지 수집되지 않게 필드에 둔다.
        private static readonly ConsoleControlHandler Handler = OnConsoleControl;

        private delegate bool ConsoleControlHandler(int type);

        private static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding = new UTF8Encoding(false);
            }
            catch (IOException)
            {
                // 콘솔이 없으면(서비스·작업 스케줄러) 그대로 쓴다.
            }

            HeadlessOptions options;
            try
            {
                options = HeadlessOptions.Parse(args);
            }
            catch (ArgumentException ex)
            {
                Console.Error.WriteLine(ex.Message);
                Console.Error.WriteLine();
                Console.Error.WriteLine(HeadlessOptions.Usage);
                return HeadlessExitCode.Usage;
            }

            if (options.Help)
            {
                Console.WriteLine(EmulatorProduct.Line);
                Console.WriteLine();
                Console.WriteLine(HeadlessOptions.Usage);
                return HeadlessExitCode.Ok;
            }

            if (options.ShowVersion)
            {
                Console.WriteLine(EmulatorProduct.Line);
                return HeadlessExitCode.Ok;
            }

            if (options.InstallService || options.UninstallService)
                return ServiceCommands.Run(options, Assembly.GetEntryAssembly()!.Location, Console.Out);

            if (options.ServiceMode)
            {
                if (Environment.UserInteractive)
                {
                    Console.Error.WriteLine("--service는 서비스 관리자가 띄울 때 쓴다. 서비스로 두려면 --install-service로 설치한다.");
                    return HeadlessExitCode.Usage;
                }

                using var service = new HeadlessService(options);
                ServiceBase.Run(service);
                return service.ExitCode;
            }

            // 띄운 쪽(작업 스케줄러, 다른 프로그램)이 Ctrl+C를 무시하게 해 두었으면 그 속성을 물려받는다. 되살린다.
            SetConsoleCtrlHandler(IntPtr.Zero, false);
            SetConsoleCtrlHandler(Handler, true);
            try
            {
                if (options.Mcp) return RunMcp(options.SettingsPath);
                if (options.InitAgent) options.ConsolePath = Assembly.GetEntryAssembly()!.Location;

                // 확인은 사람이 콘솔에서 한다. 파이프로 넘긴 글은 확인으로 치지 않는다.
                if (!Console.IsInputRedirected) options.ReadLine = Console.ReadLine;
                return HeadlessRunner.RunAsync(options, Console.Out, Stop.Token).GetAwaiter().GetResult();
            }
            finally
            {
                Finished.Set();
            }
        }

        /// <summary>
        /// stdin·stdout은 MCP 메시지(UTF-8, 한 줄에 하나)만 오간다. 콘솔 코드 페이지와 관계없이 UTF-8로 열고,
        /// 다른 곳이 Console.Out에 쓰는 글은 stderr로 보낸다(프로토콜에 섞이면 클라이언트가 끊는다).
        /// </summary>
        private static int RunMcp(string settingsPath)
        {
            var utf8 = new UTF8Encoding(false);
            var input = new StreamReader(Console.OpenStandardInput(), utf8, false);
            var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { NewLine = "\n" };
            var log = Console.Error;
            Console.SetOut(log);
            return NexaEmulator.Mcp.EmulatorMcpServer.RunAsync(settingsPath, input, output, log, Stop.Token).GetAwaiter().GetResult();
        }

        private static bool OnConsoleControl(int type)
        {
            switch (type)
            {
                case CtrlC:
                case CtrlBreak:
                    // 두 번째는 기본 처리(바로 끝냄)에 맡긴다. 닫다가 멈췄을 때 빠져나올 길이다.
                    if (Stop.IsCancellationRequested) return false;
                    // 닫는 일이 이 스레드에서 돌지 않게 넘긴다(그동안 두 번째 Ctrl+C를 받을 수 있게).
                    Task.Run(() => Stop.Cancel());
                    return true;
                case CtrlClose:
                case CtrlLogoff:
                case CtrlShutdown:
                    // 이 처리기가 돌아오면 Windows가 프로세스를 끝낸다(몇 초 안에). 그 전에 장치를 닫고 기록 파일을 비운다.
                    Task.Run(() => Stop.Cancel());
                    Finished.Wait(TimeSpan.FromSeconds(4));
                    return true;
                default:
                    return false;
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetConsoleCtrlHandler(ConsoleControlHandler handler, [MarshalAs(UnmanagedType.Bool)] bool add);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetConsoleCtrlHandler(IntPtr handler, [MarshalAs(UnmanagedType.Bool)] bool add);
    }
}
