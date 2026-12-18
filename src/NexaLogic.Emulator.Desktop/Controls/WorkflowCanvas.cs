using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using NexaLogic.Emulator.Workflows;

namespace NexaLogic.Emulator.Desktop.Controls
{
    public enum NodeVisualState
    {
        None,
        Running,
        Succeeded,
        Failed,
    }

    /// <summary>
    /// 워크플로우를 상자와 화살표로 그린다. 상자를 끌어 옮기고, 눌러 고른다.
    /// 실행 중에는 노드 상태(실행 중·성공·실패)를 색으로 보인다.
    /// </summary>
    public sealed class WorkflowCanvas : Canvas
    {
        public const double NodeWidth = 200;
        public const double NodeHeight = 76;

        private static readonly Brush EdgeBrush = new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0x60));
        private static readonly Brush SelectedBrush = Brushes.DodgerBlue;
        private readonly Dictionary<string, NodeVisualState> _states = new Dictionary<string, NodeVisualState>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _ports = new Dictionary<string, string>(StringComparer.Ordinal);
        private WorkflowModel? _model;
        private string? _selected;
        private string? _dragging;
        private Point _dragOffset;

        public WorkflowCanvas()
        {
            Background = Brushes.WhiteSmoke;
            ClipToBounds = true;
            MouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource == this) Select(null);
            };
        }

        /// <summary>고른 노드가 바뀌었다(null이면 고른 것 없음).</summary>
        public event EventHandler<string?>? SelectionChanged;

        /// <summary>노드를 끌어 옮겼다(모델의 X, Y가 바뀌었다).</summary>
        public event EventHandler? NodeMoved;

        public WorkflowModel? Model
        {
            get => _model;
            set
            {
                _model = value;
                _selected = null;
                _states.Clear();
                _ports.Clear();
                Redraw();
            }
        }

        public string? SelectedNodeId => _selected;

        public void Select(string? nodeId)
        {
            if (_selected == nodeId) return;
            _selected = nodeId;
            Redraw();
            SelectionChanged?.Invoke(this, nodeId);
        }

        public void SetNodeState(string nodeId, NodeVisualState state, string? port = null)
        {
            _states[nodeId] = state;
            if (port != null) _ports[nodeId] = port;
            Redraw();
        }

        public void ClearStates()
        {
            _states.Clear();
            _ports.Clear();
            Redraw();
        }

        public void Redraw()
        {
            Children.Clear();
            if (_model is null)
            {
                Width = double.NaN;
                Height = double.NaN;
                return;
            }

            foreach (var edge in _model.Edges) DrawEdge(edge);
            foreach (var node in _model.Nodes) DrawNode(node);

            Width = Math.Max(600, _model.Nodes.Select(n => n.X + NodeWidth + 40).DefaultIfEmpty(0).Max());
            Height = Math.Max(300, _model.Nodes.Select(n => n.Y + NodeHeight + 40).DefaultIfEmpty(0).Max());
        }

        private void DrawNode(NodeModel node)
        {
            _states.TryGetValue(node.Id, out var state);
            var background = state switch
            {
                NodeVisualState.Running => (Brush)new SolidColorBrush(Color.FromRgb(0xBB, 0xDE, 0xFB)),
                NodeVisualState.Succeeded => new SolidColorBrush(Color.FromRgb(0xC8, 0xE6, 0xC9)),
                NodeVisualState.Failed => new SolidColorBrush(Color.FromRgb(0xFF, 0xCD, 0xD2)),
                _ => Brushes.White,
            };

            var title = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(node.Label) ? node.Id : node.Label + " (" + node.Id + ")",
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var type = new TextBlock
            {
                Text = (node.Type?.DisplayName ?? node.TypeId) + (_ports.TryGetValue(node.Id, out var port) ? "  → " + port : string.Empty),
                Foreground = Brushes.DimGray,
                FontSize = 11,
            };
            var summary = new TextBlock
            {
                Text = node.Summary(),
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 32,
                FontSize = 11,
            };
            var panel = new StackPanel();
            panel.Children.Add(title);
            panel.Children.Add(type);
            panel.Children.Add(summary);

            var box = new Border
            {
                Width = NodeWidth,
                Height = NodeHeight,
                Background = background,
                BorderBrush = node.Id == _selected ? SelectedBrush : Brushes.Gray,
                BorderThickness = new Thickness(node.Id == _selected ? 2.5 : 1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 4, 6, 4),
                Child = panel,
                Cursor = Cursors.SizeAll,
                ToolTip = (node.Type?.Description ?? node.TypeId) + Environment.NewLine + node.Summary(),
                Tag = node.Id,
            };
            box.MouseLeftButtonDown += OnNodeMouseDown;
            box.MouseMove += OnNodeMouseMove;
            box.MouseLeftButtonUp += OnNodeMouseUp;
            SetLeft(box, node.X);
            SetTop(box, node.Y);
            Children.Add(box);
        }

        private void DrawEdge(EdgeModel edge)
        {
            var from = _model!.FindNode(edge.FromNode);
            var to = _model.FindNode(edge.ToNode);
            if (from is null || to is null) return;

            var outputs = from.OutputPorts;
            var index = Math.Max(0, outputs.ToList().IndexOf(edge.FromPort));
            var start = new Point(from.X + NodeWidth, from.Y + NodeHeight * (index + 1) / (outputs.Count + 1));
            var end = new Point(to.X, to.Y + NodeHeight / 2);
            var bend = Math.Max(40, Math.Abs(end.X - start.X) / 2);

            var figure = new PathFigure { StartPoint = start };
            figure.Segments.Add(new BezierSegment(new Point(start.X + bend, start.Y), new Point(end.X - bend, end.Y), end, true));
            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            Children.Add(new Path { Data = geometry, Stroke = EdgeBrush, StrokeThickness = 1.5 });

            // 화살촉
            var arrow = new Polygon
            {
                Points = new PointCollection { end, new Point(end.X - 9, end.Y - 5), new Point(end.X - 9, end.Y + 5) },
                Fill = EdgeBrush,
            };
            Children.Add(arrow);

            if (outputs.Count > 1 || edge.FromPort != "out")
            {
                var label = new TextBlock { Text = edge.FromPort, FontSize = 10, Foreground = Brushes.DimGray, Background = Brushes.WhiteSmoke };
                SetLeft(label, start.X + 4);
                SetTop(label, start.Y - 14);
                Children.Add(label);
            }
        }

        private void OnNodeMouseDown(object sender, MouseButtonEventArgs e)
        {
            var box = (Border)sender;
            var id = (string)box.Tag;
            _dragging = id;
            _dragOffset = e.GetPosition(box);
            box.CaptureMouse();
            if (_selected != id) Select(id);
            e.Handled = true;
        }

        private void OnNodeMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragging is null || e.LeftButton != MouseButtonState.Pressed || _model is null) return;
            var node = _model.FindNode(_dragging);
            if (node is null) return;
            var position = e.GetPosition(this);
            node.X = Math.Max(0, Math.Round((position.X - _dragOffset.X) / 10) * 10);
            node.Y = Math.Max(0, Math.Round((position.Y - _dragOffset.Y) / 10) * 10);
            var captured = Mouse.Captured;
            Redraw();
            // 다시 그리면 상자가 새로 만들어지므로 같은 노드의 새 상자에 잡기를 옮긴다.
            var box = Children.OfType<Border>().FirstOrDefault(b => (string)b.Tag == node.Id);
            if (captured != null && box != null) box.CaptureMouse();
        }

        private void OnNodeMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragging is null) return;
            _dragging = null;
            ((UIElement)sender).ReleaseMouseCapture();
            Mouse.Captured?.ReleaseMouseCapture();
            NodeMoved?.Invoke(this, EventArgs.Empty);
        }
    }
}
