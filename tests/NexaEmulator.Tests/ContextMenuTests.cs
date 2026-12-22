using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>오른쪽 단추 메뉴 스타일. 구분선이 든 메뉴를 열 때 예외가 났던 것을 막는다.</summary>
    [Collection(WpfCollection.Name)]
    public class ContextMenuTests
    {
        private readonly WpfThread _wpf;

        public ContextMenuTests(WpfThread wpf) => _wpf = wpf;

        [Fact]
        public void Menu_with_a_separator_opens()
        {
            _wpf.Run(() =>
            {
                var target = new Border();
                WpfThread.Show(target, window =>
                {
                    var item = new MenuItem { Header = "되돌리기" };
                    var separator = new Separator();
                    var menu = new ContextMenu
                    {
                        Style = (Style)window.FindResource("Nx.ContextMenu"),
                        PlacementTarget = target,
                        Placement = PlacementMode.Center,
                    };
                    menu.Items.Add(item);
                    menu.Items.Add(separator);
                    menu.Items.Add(new MenuItem { Header = "노드 삭제" });

                    menu.IsOpen = true;
                    try
                    {
                        WpfThread.Settle();
                        Assert.Same(window.FindResource("Nx.MenuItem"), item.Style.BasedOn);
                        Assert.Same(window.FindResource("Nx.MenuSeparator"), separator.Style.BasedOn);
                        Assert.True(separator.ActualHeight > 0 && separator.ActualWidth > 0, "구분선이 보이지 않는다");
                    }
                    finally
                    {
                        menu.IsOpen = false;
                    }
                });
            });
        }
    }
}
