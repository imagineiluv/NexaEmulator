using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>캔버스 카드에서 오른쪽 단추로 메뉴를 열 때의 고르기.</summary>
    [Collection(WpfCollection.Name)]
    public class WorkflowCanvasTests
    {
        private readonly WpfThread _wpf;

        public WorkflowCanvasTests(WpfThread wpf) => _wpf = wpf;

        [Fact]
        public void Pressing_the_right_button_keeps_the_card_that_opens_the_menu()
        {
            WithCanvas((canvas, card) =>
            {
                card.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = UIElement.MouseRightButtonDownEvent });

                Assert.Contains(card, canvas.Children.Cast<UIElement>());
            });
        }

        [Fact]
        public void Opening_the_menu_on_a_card_selects_its_node()
        {
            WithCanvas((canvas, card) =>
            {
                OpenMenu(((Panel)card.Child).Children[0]);
                Assert.Equal("b", canvas.SelectedNodeId);

                // 빈 곳에서 열면 고른 것을 그대로 둔다(붙여넣기 등은 고른 노드와 상관없다).
                OpenMenu(canvas);
                Assert.Equal("b", canvas.SelectedNodeId);
            });
        }

        private void WithCanvas(Action<WorkflowCanvas, Border> test)
        {
            _wpf.Run(() =>
            {
                var model = new WorkflowModel("test", "시험");
                model.Nodes.Add(new NodeModel("a", "log") { X = 40, Y = 40 });
                model.Nodes.Add(new NodeModel("b", "log") { X = 300, Y = 40 });
                var canvas = new WorkflowCanvas { Model = model };
                WpfThread.Show(canvas, _ => test(canvas, canvas.Children.OfType<Border>().Single(b => b.Tag as string == "b")));
            });
        }

        // 메뉴가 열릴 때 WPF가 보내는 이벤트. 만드는 방법을 공개하지 않아 리플렉션으로 만든다.
        private static void OpenMenu(UIElement source)
        {
            var args = (ContextMenuEventArgs)Activator.CreateInstance(
                typeof(ContextMenuEventArgs), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { source, true }, null)!;
            source.RaiseEvent(args);
        }
    }
}
