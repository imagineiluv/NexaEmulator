using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using NexaEmulator.Presentation;

namespace NexaEmulator.Desktop.Controls
{
    /// <summary>
    /// 창 위쪽 알림 막대(메시지 상자 대신). <see cref="Show"/>로 띄우고, 성공 알림은 잠깐 뒤 저절로 닫는다.
    /// 새 알림이 오면 앞의 것을 바꿔 보인다(앞의 것은 알림 목록에 남는다).
    /// </summary>
    public partial class NoticeBar : UserControl
    {
        private readonly DispatcherTimer _autoClose = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };

        public NoticeBar()
        {
            InitializeComponent();
            _autoClose.Tick += (s, e) => Hide();
        }

        /// <summary>"알림 목록" 단추를 누르면. 처리기가 없으면 단추를 보이지 않는다.</summary>
        public event EventHandler? MoreRequested;

        /// <summary>지금 보이는 알림.</summary>
        public Notice? Current { get; private set; }

        public void Show(Notice notice)
        {
            Current = notice ?? throw new ArgumentNullException(nameof(notice));
            var (glyph, brush, soft) = Look(notice.Level);
            Glyph.Text = glyph;
            Glyph.SetResourceReference(TextBlock.ForegroundProperty, brush);
            Frame.SetResourceReference(Border.BackgroundProperty, soft);
            Frame.SetResourceReference(Border.BorderBrushProperty, brush);
            TitleText.Text = notice.Title;
            DetailText.Text = notice.Detail ?? string.Empty;
            DetailScroll.Visibility = notice.Detail is null ? Visibility.Collapsed : Visibility.Visible;
            DetailScroll.ScrollToTop();
            MoreButton.Visibility = MoreRequested is null ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetName(Frame, notice.Title);
            Visibility = Visibility.Visible;

            _autoClose.Stop();
            if (notice.ClosesItself) _autoClose.Start();

            // 화면 읽기 프로그램이 알림을 읽게 한다.
            UIElementAutomationPeer.FromElement(Frame)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        public void Hide()
        {
            _autoClose.Stop();
            Current = null;
            Visibility = Visibility.Collapsed;
        }

        /// <summary>알림 무게마다 아이콘, 진한 색, 옅은 배경 자원 이름.</summary>
        public static (string Glyph, string Brush, string Soft) Look(NoticeLevel level) => level switch
        {
            NoticeLevel.Error => ("", "Nx.Danger", "Nx.DangerSoft"),
            NoticeLevel.Warning => ("", "Nx.Warning", "Nx.WarningSoft"),
            NoticeLevel.Success => ("", "Nx.Success", "Nx.SuccessSoft"),
            _ => ("", "Nx.Accent", "Nx.AccentSoft"),
        };

        private void OnClose(object sender, RoutedEventArgs e) => Hide();

        private void OnMore(object sender, RoutedEventArgs e) => MoreRequested?.Invoke(this, EventArgs.Empty);
    }
}
