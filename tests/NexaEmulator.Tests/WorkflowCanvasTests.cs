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

        [Fact]
        public void A_node_with_a_problem_gets_a_mark_and_the_text()
        {
            WithCanvas((canvas, card) =>
            {
                var catalog = NexaEmulator.Tags.TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null);
                Border Card(string id) => canvas.Children.OfType<Border>().Single(b => b.Tag as string == id);
                int Marks(string id) => ((Panel)Card(id).Child).Children.OfType<Border>().Count();
                var node = canvas.Model!.FindNode("b")!;
                node.SetText(node.Type!.Properties.Single(), "{EQ_STATUS.MOED}");
                canvas.SetWarnings(canvas.Model.FindTagProblems(catalog));
                Assert.Equal(0, Marks("a"));
                Assert.Equal(1, Marks("b"));
                Assert.StartsWith("⚠ {EQ_STATUS.MOED}의 블록 EQ_STATUS에 항목 'MOED'가 없다. 혹시 MODE?", (string)Card("b").ToolTip);

                // 표시를 누르거나 메뉴를 열어도 그 카드다.
                OpenMenu(((Panel)Card("b").Child).Children.OfType<Border>().Single());
                Assert.Equal("b", canvas.SelectedNodeId);

                // 같은 경고면 다시 그리지 않고, 고치면 표시가 없어진다.
                var before = Card("b");
                canvas.SetWarnings(canvas.Model.FindTagProblems(catalog));
                Assert.Same(before, Card("b"));
                node.SetText(node.Type!.Properties.Single(), "{EQ_STATUS.MODE}");
                canvas.SetWarnings(canvas.Model.FindTagProblems(catalog));
                Assert.Equal(0, Marks("b"));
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
