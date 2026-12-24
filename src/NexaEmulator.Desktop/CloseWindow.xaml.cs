using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using NexaEmulator.Runtime;
using NexaOps.Common.Wpf;

namespace NexaEmulator.Desktop
{
    /// <summary>
    /// 장치가 도는데 창을 닫을 때 한 번 묻는다. 끄기를 누르면 <c>DialogResult</c>가 참이다.
    /// 묻지 않기로 한 것은 끄기를 눌렀을 때만 따른다(<see cref="DontAskAgain"/>).
    /// </summary>
    public partial class CloseWindow : Window
    {
        /// <summary>layout.txt에서 묻지 않기로 한 것을 적는 이름. 값이 <see cref="DontAsk"/>면 묻지 않는다.</summary>
        public const string SettingName = "askOnClose";

        public const string DontAsk = "no";

        public CloseWindow(string message)
        {
            InitializeComponent();
            MessageText.Text = message ?? throw new ArgumentNullException(nameof(message));
            SourceInitialized += (s, e) => ThemeManager.ApplyTitleBar(this);
            Loaded += (s, e) => CancelButton.Focus();
        }

        /// <summary>끄기를 누르면서 다음부터 묻지 않기로 했는지.</summary>
        public bool DontAskAgain => DialogResult == true && DontAskBox.IsChecked == true;

        /// <summary>끄면 무엇이 멈추는지 적은 글. 접속을 받는 장치가 없으면 물을 것이 없어 null.</summary>
        public static string? Describe(IEnumerable<PlcDevice> devices)
        {
            if (devices is null) throw new ArgumentNullException(nameof(devices));
            var listening = devices.Where(d => d.IsListening).ToList();
            if (listening.Count == 0) return null;
            var clients = listening.Sum(d => d.ConnectedClientCount);
            return "장치 " + listening.Count + "대가 접속을 받는 중이다. " +
                   (clients == 0 ? "끄면 클라이언트가 붙지 못한다." : "지금 붙어 있는 클라이언트 연결 " + clients + "개가 끊긴다.");
        }

        private void OnCloseClick(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
