using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using NexaEmulator.Desktop;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>화면 부품 시험은 모두 이 묶음에 넣는다: WPF는 프로세스에 Application을 하나만 둔다.</summary>
    [CollectionDefinition(Name)]
    public class WpfCollection : ICollectionFixture<WpfThread>
    {
        public const string Name = "WPF";
    }

    /// <summary>
    /// 화면 부품 시험용 STA 스레드 하나. 프로그램과 같은 리소스(App.xaml)를 올린다.
    /// 메인 창은 사용자 폴더의 설정을 읽고 쓰므로 여기서 띄우지 않는다.
    /// </summary>
    public sealed class WpfThread : IDisposable
    {
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _ready = new ManualResetEventSlim();
        private Dispatcher? _ui;
        private Exception? _startError;

        public WpfThread()
        {
            _thread = new Thread(Main) { IsBackground = true, Name = "WPF 시험" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            if (!_ready.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("WPF 시험 스레드가 뜨지 않았다.");
            if (_startError != null) throw new InvalidOperationException("WPF 시험 스레드를 띄우지 못했다.", _startError);
        }

        public void Run(Action action)
        {
            Exception? error = null;
            _ui!.Invoke(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            });
            if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
        }

        /// <summary>미뤄 둔 화면 일(배치, 바인딩)을 끝낸다. <see cref="Run"/> 안에서 부른다.</summary>
        public static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        /// <summary>내용을 화면 밖 창에 올려 보고 닫는다. <see cref="Run"/> 안에서 부른다.</summary>
        public static void Show(FrameworkElement content, Action<Window> test)
        {
            var window = new Window
            {
                Content = content,
                Width = 900,
                Height = 600,
                Left = -5000,
                Top = -5000,
                WindowStartupLocation = WindowStartupLocation.Manual,
                ShowInTaskbar = false,
                ShowActivated = false,
            };
            window.Show();
            try
            {
                Settle();
                test(window);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>스레드를 끝낸다. 남겨 두면 시험이 끝난 뒤에도 시험 프로그램이 끝나지 않는다.</summary>
        public void Dispose()
        {
            _ui?.InvokeShutdown();
            _thread.Join(TimeSpan.FromSeconds(10));
            _ready.Dispose();
        }

        private void Main()
        {
            try
            {
                if (Application.ResourceAssembly is null) Application.ResourceAssembly = typeof(App).Assembly;
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.InitializeComponent();
                _ui = Dispatcher.CurrentDispatcher;
            }
            catch (Exception ex)
            {
                _startError = ex;
            }

            _ready.Set();
            if (_startError is null) Dispatcher.Run();
        }
    }
}
