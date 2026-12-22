using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Workflows;

namespace NexaEmulator.Desktop.Controls
{
    public enum NodeVisualState
    {
        None,
        Running,
        Succeeded,
        Failed,
    }

    /// <summary>
    /// 워크플로우를 카드와 곡선으로 그린다. 카드를 끌어 옮기고, 눌러 고른다.
    /// 실행 중에는 노드 상태와 지나간 연결을 색으로, 기다리는 노드는 남은 시간을 막대로 보인다.
    /// 색은 화면 테마(Nx.* 리소스)에서 가져오므로 테마를 바꾸면 <see cref="Redraw"/>를 부른다.
    /// </summary>
    public sealed class WorkflowCanvas : Canvas
    {
        public const double NodeWidth = 210;

        /// <summary>노드 카드 높이. 요약 두 줄, 또는 요약 한 줄 + 남은 시간 막대가 들어간다.</summary>
        public const double NodeHeight = 96;

        /// <summary>노드 카드 높이(지금은 모두 같다).</summary>
        public static double HeightOf(NodeModel node) => NodeHeight;

        private const double MinZoom = 0.4;
        private const double MaxZoom = 2.0;

        private readonly Dictionary<string, NodeVisualState> _states = new Dictionary<string, NodeVisualState>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _ports = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, DateTimeOffset> _startedAt = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        private IReadOnlyDictionary<string, IReadOnlyList<string>> _warnings = new Dictionary<string, IReadOnlyList<string>>();
        private readonly List<Progress> _progress = new List<Progress>();
        private readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        private readonly ScaleTransform _scale = new ScaleTransform(1, 1);
        private WorkflowModel? _model;
        private string? _selected;
        private string? _dragging;
        private Point _dragOffset;
        private Size _viewport;

        public WorkflowCanvas()
        {
            ClipToBounds = true;
            Focusable = true;
            FocusVisualStyle = null;
            LayoutTransform = _scale;
            _tick.Tick += (s, e) => UpdateProgress();
            // 노드 카드는 누름을 스스로 처리하므로, 여기 오는 것은 빈 곳·연결선이다. 끌면 화면을 옮기고, 끌지 않고 떼면 고른 것을 푼다.
            MouseLeftButtonDown += (s, e) =>
            {
                // 먼저 포커스를 옮겨 오른쪽 칸 글 상자의 입력을 지금 고른 노드에 넣게 한다.
                Focus();
                BeginPan(e, MouseButton.Left, e.OriginalSource == this);
                e.Handled = true;
            };
        }

        /// <summary>고른 노드가 바뀌었다(null이면 고른 것 없음).</summary>
        public event EventHandler<string?>? SelectionChanged;

        /// <summary>노드를 끌어 옮겼다(모델의 X, Y가 바뀌었다).</summary>
        public event EventHandler? NodeMoved;

        public event EventHandler? ZoomChanged;

        public WorkflowModel? Model
        {
            get => _model;
            set
            {
                _model = value;
                _selected = null;
                _warnings = new Dictionary<string, IReadOnlyList<string>>();
                _states.Clear();
                _ports.Clear();
                _startedAt.Clear();
                Redraw();
            }
        }

        public string? SelectedNodeId => _selected;

        public double Zoom
        {
            get => _scale.ScaleX;
            set
            {
                var zoom = Math.Max(MinZoom, Math.Min(MaxZoom, Math.Round(value, 2)));
                if (Math.Abs(zoom - _scale.ScaleX) < 0.001) return;
                _scale.ScaleX = zoom;
                _scale.ScaleY = zoom;
                UpdateSize();
                ZoomChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>캔버스를 담은 스크롤 영역 크기. 점 배경이 영역을 다 채우게 한다.</summary>
        public Size Viewport
        {
            get => _viewport;
            set
            {
                _viewport = value;
                UpdateSize();
            }
        }

        public void Select(string? nodeId)
        {
            if (_selected == nodeId) return;
            _selected = nodeId;
            Redraw();
            SelectionChanged?.Invoke(this, nodeId);
        }

        /// <summary>
        /// 메뉴를 연 카드의 노드를 먼저 고른다(메뉴가 그 노드에 쓴다). 단추를 누를 때 고르면 카드를 새로 그리므로,
        /// 뗄 때 메뉴를 열 카드가 이미 없어져 메뉴가 열리지 않는다.
        /// </summary>
        protected override void OnContextMenuOpening(ContextMenuEventArgs e)
        {
            var at = e.OriginalSource as DependencyObject;
            while (at != null && !(at is NodeCard) && at != this)
            {
                at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
            }

            // 먼저 포커스를 옮겨 오른쪽 칸 글 상자의 입력을 지금 고른 노드에 넣게 한다.
            Focus();
            if (at is NodeCard card) Select(card.NodeId);
            base.OnContextMenuOpening(e);
        }

        /// <summary>노드 카드가 둘러싼 ScrollViewer 안에 보이도록 스크롤한다. 크기가 바뀐 뒤에 해야 해서 한 박자 늦춘다.</summary>
        public void ScrollToNode(string nodeId)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var node = _model?.Nodes.FirstOrDefault(n => n.Id == nodeId);
                if (node is null) return;
                BringIntoView(new Rect(Math.Max(0, node.X - 40), Math.Max(0, node.Y - 40), NodeWidth + 80, NodeHeight + 80));
            }), DispatcherPriority.Loaded);
        }

        /// <summary>노드 상태를 바꾼다. <paramref name="port"/>는 끝난 노드가 나간 포트, <paramref name="at"/>은 상태가 바뀐 시각.</summary>
        public void SetNodeState(string nodeId, NodeVisualState state, string? port = null, DateTimeOffset? at = null)
        {
            _states[nodeId] = state;
            if (state == NodeVisualState.Running)
            {
                _startedAt[nodeId] = at ?? DateTimeOffset.Now;
                _ports.Remove(nodeId);
            }
            else
            {
                _startedAt.Remove(nodeId);
                if (port != null) _ports[nodeId] = port;
            }

            Redraw();
        }

        /// <summary>노드마다 태그·값 경고(노드 id → 글). 경고가 있는 카드는 모서리에 표시하고, 마우스를 올리면 글을 보인다.</summary>
        public void SetWarnings(IEnumerable<TagProblem> problems)
        {
            var warnings = problems.Where(p => p.NodeId != null).GroupBy(p => p.NodeId!, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(p => p.Message).Distinct().ToList(), StringComparer.Ordinal);
            if (warnings.Count == _warnings.Count && warnings.All(w => _warnings.TryGetValue(w.Key, out var old) && old.SequenceEqual(w.Value))) return;
            _warnings = warnings;
            Redraw();
        }

        public void ClearStates()
        {
            _states.Clear();
            _ports.Clear();
            _startedAt.Clear();
            Redraw();
        }

        /// <summary>
        /// 배율을 바꾸되, 둘러싼 스크롤 영역의 <paramref name="anchor"/>(영역 기준 좌표, 없으면 가운데) 아래에 있던 점을 그 자리에 둔다.
        /// </summary>
        public void ZoomAround(double zoom, Point? anchor = null)
        {
            var scroller = Scroller;
            if (scroller is null)
            {
                Zoom = zoom;
                return;
            }

            var at = anchor ?? new Point(scroller.ViewportWidth / 2, scroller.ViewportHeight / 2);
            var old = Zoom;
            var point = new Point((scroller.HorizontalOffset + at.X) / old, (scroller.VerticalOffset + at.Y) / old);
            Zoom = zoom;
            if (Math.Abs(Zoom - old) < 0.001) return;
            scroller.UpdateLayout();
            scroller.ScrollToHorizontalOffset(Math.Max(0, point.X * Zoom - at.X));
            scroller.ScrollToVerticalOffset(Math.Max(0, point.Y * Zoom - at.Y));
        }

        /// <summary>노드가 모두 보이게 배율을 맞춘다. 배율은 <paramref name="minZoom"/>~<paramref name="maxZoom"/> 안에서 고른다(작으면 스크롤한다).</summary>
        public void FitToViewport(double maxZoom, double minZoom = MinZoom)
        {
            if (_model is null || _model.Nodes.Count == 0 || _viewport.Width < 50 || _viewport.Height < 50) return;
            var width = _model.Nodes.Max(n => n.X) + NodeWidth + 80;
            var height = _model.Nodes.Max(n => n.Y) + NodeHeight + 80;
            Zoom = Math.Max(minZoom, Math.Min(maxZoom, Math.Min(_viewport.Width / width, _viewport.Height / height)));
            // 옮겨 둔 화면도 처음 자리로 돌린다(맞춘 배율은 왼쪽 위부터 노드가 다 보이게 잡았다).
            var scroller = Scroller;
            if (scroller is null) return;
            scroller.UpdateLayout();
            scroller.ScrollToHome();
        }

        public void Redraw()
        {
            Children.Clear();
            _progress.Clear();
            Background = DotBrush();
            if (_model is null)
            {
                _tick.Stop();
                UpdateSize();
                return;
            }

            foreach (var edge in _model.Edges) DrawEdge(edge);
            foreach (var node in _model.Nodes) DrawNode(node);
            UpdateSize();
            UpdateProgress();
            if (_progress.Count > 0) _tick.Start();
            else _tick.Stop();
        }

        private void UpdateSize()
        {
            var zoom = _scale.ScaleX;
            var contentWidth = _model?.Nodes.Select(n => n.X + NodeWidth + 60).DefaultIfEmpty(0).Max() ?? 0;
            var contentHeight = _model?.Nodes.Select(n => n.Y + NodeHeight + 90).DefaultIfEmpty(0).Max() ?? 0;
            // 오른쪽·아래로 보이는 영역의 반만큼 빈 곳을 더 둔다. 끌어서 옮기거나 마우스 자리에서 확대할 때 끝에 막히지 않게.
            var viewWidth = Math.Max(0, _viewport.Width - 2) / zoom;
            var viewHeight = Math.Max(0, _viewport.Height - 2) / zoom;
            Width = Math.Max(contentWidth > 0 ? contentWidth + viewWidth / 2 : 0, viewWidth);
            Height = Math.Max(contentHeight > 0 ? contentHeight + viewHeight / 2 : 0, viewHeight);
        }

        // ───────── 노드 ─────────

        private void DrawNode(NodeModel node)
        {
            _states.TryGetValue(node.Id, out var state);
            var selected = node.Id == _selected;
            var running = state == NodeVisualState.Running;
            var failed = state == NodeVisualState.Failed;
            var accent = Brush("Nx.Accent");

            var title = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(node.Label) ? node.Id : node.Label,
                FontWeight = FontWeights.SemiBold,
                FontSize = FontOf("Nx.FontBody"),
                Foreground = Brush("Nx.Text"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var icon = new TextBlock
            {
                FontFamily = IconFont,
                FontSize = FontOf("Nx.FontSubtitle"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
            };
            switch (state)
            {
                case NodeVisualState.Running:
                    icon.Text = IconGlyphs.OfNodeType(node.TypeId);
                    icon.Foreground = accent;
                    break;
                case NodeVisualState.Succeeded:
                    icon.Text = IconGlyphs.Success;
                    icon.Foreground = Brush("Nx.Success");
                    break;
                case NodeVisualState.Failed:
                    icon.Text = IconGlyphs.Error;
                    icon.Foreground = Brush("Nx.Danger");
                    break;
                default:
                    icon.Text = IconGlyphs.OfNodeType(node.TypeId);
                    icon.Foreground = Brush("Nx.TextSubtle");
                    break;
            }

            var header = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(icon, Dock.Right);
            header.Children.Add(icon);
            header.Children.Add(title);

            var (badgeText, badgeSoft) = BadgeColors(node.TypeId);
            var port = _ports.TryGetValue(node.Id, out var p) && p != "out" ? p : null;
            var badge = new Border
            {
                Background = Brush(badgeSoft),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1, 6, 2),
                Margin = new Thickness(0, 5, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock
                {
                    Text = (node.Type?.DisplayName ?? node.TypeId) + (port is null ? string.Empty : " → " + port),
                    FontSize = FontOf("Nx.FontCaption"),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brush(badgeText),
                },
            };

            // 요약은 두 줄까지. 기다리는 노드가 도는 동안은 한 줄 + 남은 시간 막대.
            var duration = running ? DurationOf(node) : null;
            var summary = new TextBlock
            {
                Text = node.Summary(),
                FontSize = FontOf("Nx.FontCaption"),
                LineHeight = 14,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Foreground = Brush("Nx.TextMuted"),
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = duration is null ? 28 : 14,
                Margin = new Thickness(0, 5, 0, 0),
            };

            var panel = new StackPanel();
            panel.Children.Add(header);
            panel.Children.Add(badge);
            panel.Children.Add(summary);
            if (duration is double total) panel.Children.Add(ProgressRow(node.Id, total, accent));

            // 카드 모서리의 경고 표시. 카드 안에 두어 끌기·고르기·메뉴가 카드와 같다.
            _warnings.TryGetValue(node.Id, out var warnings);
            var content = new Grid { Children = { panel } };
            var padding = new Thickness(selected || running ? 12 : 13, selected || running ? 10 : 11, selected || running ? 12 : 13, 8);
            if (warnings != null) content.Children.Add(WarningMark(padding));

            var shadowColor = selected || running ? ColorOf("Nx.Accent") : ResourceColor("Nx.ShadowColor");
            var card = new NodeCard(this, node.Id)
            {
                Width = NodeWidth,
                Height = HeightOf(node),
                Background = running ? Brush("Nx.AccentFaint") : Brush("Nx.Surface"),
                BorderBrush = selected || running ? accent : failed ? Brush("Nx.Danger") : Brush("Nx.Border"),
                BorderThickness = new Thickness(selected || running ? 2 : 1),
                CornerRadius = new CornerRadius(10),
                Padding = padding,
                Child = content,
                Cursor = Cursors.SizeAll,
                ToolTip = (warnings is null ? string.Empty : string.Join(Environment.NewLine, warnings.Select(w => "⚠ " + w)) + Environment.NewLine + Environment.NewLine) +
                          (node.Type?.Description ?? node.TypeId) + Environment.NewLine + node.Id + " · " + node.Summary(),
                Tag = node.Id,
                Effect = new DropShadowEffect
                {
                    Color = shadowColor,
                    BlurRadius = selected || running ? 18 : 10,
                    ShadowDepth = selected || running ? 0 : 1.5,
                    Direction = 270,
                    Opacity = selected || running ? 0.35 : 0.10,
                },
            };
            AutomationProperties.SetAutomationId(card, "node:" + node.Id);
            AutomationProperties.SetName(card, title.Text + " (" + (node.Type?.DisplayName ?? node.TypeId) + ")");
            if (warnings != null) AutomationProperties.SetItemStatus(card, "경고: " + string.Join(" / ", warnings));
            card.MouseLeftButtonDown += OnNodeMouseDown;
            card.MouseMove += OnNodeMouseMove;
            card.MouseLeftButtonUp += OnNodeMouseUp;
            SetLeft(card, node.X);
            SetTop(card, node.Y);
            Children.Add(card);
        }

        /// <summary>카드 오른쪽 위 모서리에 걸치는 ⚠. 카드의 안쪽 여백만큼 밖으로 뺀다.</summary>
        private FrameworkElement WarningMark(Thickness padding)
        {
            const double size = 22;
            return new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(size / 2),
                Background = Brush("Nx.WarningSoft"),
                BorderBrush = Brush("Nx.Warning"),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -padding.Top - size / 2 + 2, -padding.Right - size / 2 + 4, 0),
                Child = new TextBlock
                {
                    Text = IconGlyphs.Warning,
                    FontFamily = IconFont,
                    FontSize = FontOf("Nx.FontCaption"),
                    Foreground = Brush("Nx.Warning"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
        }

        private FrameworkElement ProgressRow(string nodeId, double totalMs, Brush accent)
        {
            var fill = new Border { Background = accent, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            var track = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = Brush("Nx.Border"),
                VerticalAlignment = VerticalAlignment.Center,
                Child = fill,
            };
            var text = new TextBlock { FontSize = FontOf("Nx.FontCaption"), Foreground = Brush("Nx.TextMuted"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            DockPanel.SetDock(text, Dock.Right);
            row.Children.Add(text);
            row.Children.Add(track);
            _progress.Add(new Progress(nodeId, totalMs, track, fill, text));
            return row;
        }

        private void UpdateProgress()
        {
            if (_progress.Count == 0)
            {
                _tick.Stop();
                return;
            }

            var now = DateTimeOffset.Now;
            foreach (var item in _progress)
            {
                if (!_startedAt.TryGetValue(item.NodeId, out var started)) continue;
                var elapsed = Math.Max(0, (now - started).TotalMilliseconds);
                var fraction = item.TotalMs <= 0 ? 1 : Math.Min(1, elapsed / item.TotalMs);
                var trackWidth = item.Track.ActualWidth > 0 ? item.Track.ActualWidth : 120;
                item.Fill.Width = trackWidth * fraction;
                item.Text.Text = Seconds(Math.Min(elapsed, item.TotalMs)) + " / " + Seconds(item.TotalMs);
            }
        }

        private static string Seconds(double ms) => (ms / 1000).ToString("0.0", CultureInfo.InvariantCulture) + "s";

        /// <summary>기다리는 노드(값 기다리기, 기다리기)의 정해진 시간(ms). 없으면 null.</summary>
        private static double? DurationOf(NodeModel node)
        {
            var name = node.TypeId == "plc.wait" ? "timeoutMs" : node.TypeId == "delay" ? "ms" : null;
            if (name is null) return null;
            return double.TryParse(node.GetText(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) && ms > 0 ? ms : (double?)null;
        }

        private static (string Text, string Soft) BadgeColors(string? typeId) => typeId switch
        {
            "plc.write" => ("Nx.Success", "Nx.SuccessSoft"),
            "plc.check" => ("Nx.Purple", "Nx.PurpleSoft"),
            "plc.wait" => ("Nx.Accent", "Nx.AccentSoft"),
            "plc.copy" => ("Nx.Success", "Nx.SuccessSoft"),
            "delay" => ("Nx.Warning", "Nx.WarningSoft"),
            "plc.read" or "var.set" or "var.random" or "var.check" or "flow.chance" => ("Nx.Purple", "Nx.PurpleSoft"),
            "flow.call" or "flow.repeat" => ("Nx.Accent", "Nx.AccentSoft"),
            _ => ("Nx.TextMuted", "Nx.SurfaceAlt"),
        };

        // ───────── 연결 ─────────

        private void DrawEdge(EdgeModel edge)
        {
            var from = _model!.FindNode(edge.FromNode);
            var to = _model.FindNode(edge.ToNode);
            if (from is null || to is null) return;

            var outputs = from.OutputPorts;
            var index = Math.Max(0, outputs.ToList().IndexOf(edge.FromPort));
            var start = new Point(from.X + NodeWidth, from.Y + HeightOf(from) * (index + 1) / (outputs.Count + 1));
            var end = new Point(to.X - 2, to.Y + HeightOf(to) / 2);

            var taken = _ports.TryGetValue(from.Id, out var port) && port == edge.FromPort;
            var stroke = taken ? Brush("Nx.Success") : Brush("Nx.Edge");

            // 다음 노드가 오른쪽에 있으면 곡선, 왼쪽이나 바로 위·아래면 두 카드를 피해 돌아가는 꺾은선.
            var figure = new PathFigure { StartPoint = start };
            Point labelAt;
            var startAt = new RoutePoint(start.X, start.Y);
            var endAt = new RoutePoint(end.X, end.Y);
            if (EdgeRoute.IsForward(BoxOf(from), BoxOf(to), startAt, endAt))
            {
                var bend = EdgeRoute.CurveBend(startAt, endAt);
                var c1 = new Point(start.X + bend, start.Y);
                var c2 = new Point(end.X - bend, end.Y);
                figure.Segments.Add(new BezierSegment(c1, c2, end, true));
                labelAt = Bezier(start, c1, c2, end, 0.35);
            }
            else
            {
                var route = EdgeRoute.Detour(BoxOf(from), BoxOf(to), startAt, endAt, _model.Nodes.Select(BoxOf), index)
                    .Select(p => new Point(p.X, p.Y))
                    .ToList();
                AddRounded(figure, route, 8);
                // 이름표는 앞 노드 옆의 첫 세로 마디 가운데에 둔다.
                labelAt = new Point(route[1].X, (route[1].Y + route[2].Y) / 2);
            }

            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            Children.Add(new Path { Data = geometry, Stroke = stroke, StrokeThickness = taken ? 2 : 1.5 });

            Children.Add(new Polygon
            {
                Points = new PointCollection { new Point(end.X + 2, end.Y), new Point(end.X - 7, end.Y - 4.5), new Point(end.X - 7, end.Y + 4.5) },
                Fill = stroke,
            });

            if (outputs.Count > 1 || edge.FromPort != "out")
            {
                var label = new Border
                {
                    Background = taken ? Brush("Nx.SuccessSoft") : Brush("Nx.Surface"),
                    BorderBrush = taken ? stroke : Brush("Nx.Border"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(7, 1, 7, 2),
                    Child = new TextBlock { Text = edge.FromPort, FontSize = FontOf("Nx.FontCaption"), Foreground = taken ? stroke : Brush("Nx.TextMuted") },
                };
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                SetLeft(label, labelAt.X - label.DesiredSize.Width / 2);
                SetTop(label, labelAt.Y - label.DesiredSize.Height / 2);
                Children.Add(label);
            }
        }

        private static NodeBox BoxOf(NodeModel node) => new NodeBox(node.X, node.Y, NodeWidth, HeightOf(node));

        /// <summary>꺾은선을 그리되, 꺾이는 곳은 반지름 <paramref name="radius"/>로 둥글린다.</summary>
        private static void AddRounded(PathFigure figure, IReadOnlyList<Point> points, double radius)
        {
            for (var i = 1; i < points.Count - 1; i++)
            {
                var into = points[i] - points[i - 1];
                var outOf = points[i + 1] - points[i];
                var r = Math.Min(radius, Math.Min(into.Length, outOf.Length) / 2);
                if (r < 0.5)
                {
                    figure.Segments.Add(new LineSegment(points[i], true));
                    continue;
                }

                into.Normalize();
                outOf.Normalize();
                figure.Segments.Add(new LineSegment(points[i] - into * r, true));
                figure.Segments.Add(new QuadraticBezierSegment(points[i], points[i] + outOf * r, true));
            }

            figure.Segments.Add(new LineSegment(points[points.Count - 1], true));
        }

        private static Point Bezier(Point p0, Point p1, Point p2, Point p3, double t)
        {
            var u = 1 - t;
            return new Point(
                u * u * u * p0.X + 3 * u * u * t * p1.X + 3 * u * t * t * p2.X + t * t * t * p3.X,
                u * u * u * p0.Y + 3 * u * u * t * p1.Y + 3 * u * t * t * p2.Y + t * t * t * p3.Y);
        }

        // ───────── 끌기 ─────────

        private void OnNodeMouseDown(object sender, MouseButtonEventArgs e)
        {
            var box = (Border)sender;
            var id = (string)box.Tag;
            _dragging = id;
            _dragOffset = e.GetPosition(box);
            Focus();
            if (_selected != id) Select(id);
            CaptureCard(id);
            e.Handled = true;
        }

        /// <summary>다시 그리면 카드가 새로 만들어지므로, 끄는 동안에는 같은 노드의 새 카드가 마우스를 잡게 한다.</summary>
        private void CaptureCard(string nodeId) =>
            Children.OfType<Border>().FirstOrDefault(b => b.Tag as string == nodeId)?.CaptureMouse();

        private void OnNodeMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragging is null || e.LeftButton != MouseButtonState.Pressed || _model is null) return;
            var node = _model.FindNode(_dragging);
            if (node is null) return;
            var position = e.GetPosition(this);
            var x = Math.Max(0, Math.Round((position.X - _dragOffset.X) / 10) * 10);
            var y = Math.Max(0, Math.Round((position.Y - _dragOffset.Y) / 10) * 10);
            if (x == node.X && y == node.Y) return;
            node.X = x;
            node.Y = y;
            Redraw();
            CaptureCard(node.Id);
        }

        private void OnNodeMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragging is null) return;
            _dragging = null;
            ((UIElement)sender).ReleaseMouseCapture();
            Mouse.Captured?.ReleaseMouseCapture();
            NodeMoved?.Invoke(this, EventArgs.Empty);
        }

        // ───────── 화면 옮기기 ─────────

        private Point? _panFrom;
        private Vector _panOffset;
        private MouseButton _panButton;
        private bool _panMoved;
        private bool _panOnBackground;

        /// <summary>캔버스를 담은 스크롤 영역.</summary>
        private ScrollViewer? Scroller
        {
            get
            {
                var at = VisualTreeHelper.GetParent(this);
                while (at != null && !(at is ScrollViewer)) at = VisualTreeHelper.GetParent(at);
                return at as ScrollViewer;
            }
        }

        /// <summary>가운데 단추는 노드 카드 위에서도 화면을 옮긴다.</summary>
        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseDown(e);
            if (e.ChangedButton != MouseButton.Middle || _dragging != null) return;
            Focus();
            BeginPan(e, MouseButton.Middle, false);
            e.Handled = true;
        }

        private void BeginPan(MouseButtonEventArgs e, MouseButton button, bool onBackground)
        {
            var scroller = Scroller;
            if (scroller is null)
            {
                if (onBackground) Select(null);
                return;
            }

            _panFrom = e.GetPosition(scroller);
            _panOffset = new Vector(scroller.HorizontalOffset, scroller.VerticalOffset);
            _panButton = button;
            _panMoved = false;
            _panOnBackground = onBackground;
            CaptureMouse();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_panFrom is null) return;
            var scroller = Scroller;
            var pressed = _panButton == MouseButton.Middle ? e.MiddleButton : e.LeftButton;
            if (scroller is null || pressed != MouseButtonState.Pressed)
            {
                EndPan();
                return;
            }

            var moved = e.GetPosition(scroller) - _panFrom.Value;
            if (!_panMoved && Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;
            _panMoved = true;
            Cursor = Cursors.SizeAll;
            scroller.ScrollToHorizontalOffset(_panOffset.X - moved.X);
            scroller.ScrollToVerticalOffset(_panOffset.Y - moved.Y);
            e.Handled = true;
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (_panFrom is null || e.ChangedButton != _panButton) return;
            var click = !_panMoved && _panOnBackground;
            EndPan();
            if (click) Select(null);
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            // 노드 카드가 잡았다 놓은 것도 여기로 올라온다. 캔버스 자신이 놓쳤을 때만 끝낸다.
            if (ReferenceEquals(e.OriginalSource, this)) EndPan();
        }

        private void EndPan()
        {
            if (_panFrom is null) return;
            _panFrom = null;
            ClearValue(CursorProperty);
            if (IsMouseCaptured) ReleaseMouseCapture();
        }

        // ───────── 테마 ─────────

        private static readonly FontFamily IconFont = new FontFamily("Segoe MDL2 Assets");

        private Brush Brush(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;

        private double FontOf(string key) => TryFindResource(key) is double size ? size : 13;

        private Color ColorOf(string key) => (TryFindResource(key) as SolidColorBrush)?.Color ?? Colors.Gray;

        private Color ResourceColor(string key) => TryFindResource(key) is Color color ? color : Colors.Black;

        private Brush DotBrush()
        {
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(Brush("Nx.Canvas"), null, new RectangleGeometry(new Rect(0, 0, 20, 20))));
            group.Children.Add(new GeometryDrawing(Brush("Nx.CanvasDot"), null, new EllipseGeometry(new Point(1.5, 1.5), 1.1, 1.1)));
            var brush = new DrawingBrush(group)
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 20, 20),
                ViewportUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, 20, 20),
                ViewboxUnits = BrushMappingMode.Absolute,
            };
            brush.Freeze();
            return brush;
        }

        /// <summary>
        /// 노드 카드. 화면 읽기 프로그램과 UI 자동화에서 노드를 고를 수 있게 목록 항목으로 드러낸다
        /// (AutomationId "node:노드id", 고르기 = 캔버스에서 누른 것과 같다).
        /// </summary>
        private sealed class NodeCard : Border
        {
            public NodeCard(WorkflowCanvas owner, string nodeId)
            {
                Owner = owner;
                NodeId = nodeId;
            }

            public WorkflowCanvas Owner { get; }

            public string NodeId { get; }

            protected override AutomationPeer OnCreateAutomationPeer() => new NodeCardPeer(this);
        }

        private sealed class NodeCardPeer : FrameworkElementAutomationPeer, ISelectionItemProvider
        {
            public NodeCardPeer(NodeCard card)
                : base(card)
            {
            }

            private NodeCard Card => (NodeCard)Owner;

            public bool IsSelected => Card.Owner.SelectedNodeId == Card.NodeId;

            public IRawElementProviderSimple? SelectionContainer => null;

            public void Select()
            {
                Card.Owner.Focus();
                Card.Owner.Select(Card.NodeId);
            }

            public void AddToSelection() => Select();

            public void RemoveFromSelection()
            {
                if (IsSelected) Card.Owner.Select(null);
            }

            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

            protected override string GetClassNameCore() => "WorkflowNode";

            public override object? GetPattern(PatternInterface patternInterface) =>
                patternInterface == PatternInterface.SelectionItem ? this : base.GetPattern(patternInterface);
        }

        private sealed class Progress
        {
            public Progress(string nodeId, double totalMs, Border track, Border fill, TextBlock text)
            {
                NodeId = nodeId;
                TotalMs = totalMs;
                Track = track;
                Fill = fill;
                Text = text;
            }

            public string NodeId { get; }

            public double TotalMs { get; }

            public Border Track { get; }

            public Border Fill { get; }

            public TextBlock Text { get; }
        }
    }
}
