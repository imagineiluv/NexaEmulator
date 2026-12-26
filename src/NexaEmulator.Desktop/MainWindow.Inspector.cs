using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexaFramework.Design.Wpf;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaFramework.Workflow.Definitions;
using NexaOps.Common;
using Condition = NexaEmulator.Workflows.Condition;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 편집기 오른쪽 칸(트리거·노드·연결).</summary>
    public partial class MainWindow
    {
        /// <summary>
        /// 이름 고르기와 검사에 쓰는 태그 목록. 설정이 가리키는 MAP을 직접 읽어 장치를 띄우지 못했어도 쓸 수 있다.
        /// 파일을 읽지 못하면 도는 장치의 목록을 쓴다.
        /// </summary>
        private TagCatalog? EditingCatalog =>
            _device is null || _host is null ? null : _editorCatalog.Get(_host.Settings, _device.Settings) ?? _device.Device?.Catalog;

        /// <summary>IOConfig가 있어 IOName으로도 블록을 가리킬 수 있는지. 없으면 화면에서 IOName을 말하지 않는다.</summary>
        private bool UsesIoNames => EditingCatalog?.IoTags.Count > 0;

        private readonly EditorCatalog _editorCatalog = new EditorCatalog();

        // ── 칸 아래 경고

        /// <summary>고른 노드와 트리거의 칸마다 없는 이름 같은 문제를 다시 보인다. 칸 하나를 고치면 다른 칸의 경고도 바뀔 수 있다(태그와 항목).</summary>
        private void ShowFieldWarnings()
        {
            var problems = _editing != null && EditingCatalog is TagCatalog catalog ? _editing.FindTagProblems(catalog) : Array.Empty<TagProblem>();
            FlowCanvas.SetWarnings(problems);
            var nodeId = _shownNode?.Id;
            var ofNode = nodeId is null ? new List<TagProblem>() : problems.Where(p => p.NodeId == nodeId).ToList();
            foreach (var row in _properties)
            {
                row.NodeTag = _shownNode?.GetText("tag") ?? string.Empty;
                row.Warnings = FieldWarning.For(ofNode, row.Info.Name, row.Value, _shownNode?.GetText("tag"));
                row.Hint = row.Info.Kind == NodePropertyKind.Tag && EditingCatalog is TagCatalog tags ? NameTemplate.DescribeMatches(row.Value, tags) : string.Empty;
            }

            var ofTrigger = problems.Where(p => p.NodeId is null).ToList();
            TriggerTagWarnings.ItemsSource = FieldWarning.For(ofTrigger, "tag", TriggerTagBox.Text);
            var names = EditingCatalog;
            ShowHint(TriggerTagHint, names is null ? string.Empty : NameTemplate.DescribeMatches(TriggerTagBox.Text, names));
            // 쓰기 트리거가 아니면 항목을 보지 않는다(칸도 꺼져 있다).
            ShowHint(TriggerItemHint, names is null || !TriggerItemBox.IsEnabled ? string.Empty : NameTemplate.DescribeEmptyItem(TriggerTagBox.Text, TriggerItemBox.Text, names));
            TriggerValueWarnings.ItemsSource = FieldWarning.For(ofTrigger, "value", TriggerValueBox.Text);
            TriggerItemWarnings.ItemsSource = FieldWarning.For(ofTrigger, "item", TriggerItemBox.Text);
            TriggerAlsoWarnings.ItemsSource = FieldWarning.For(ofTrigger, "also", TriggerAlsoBox.Text);
        }

        /// <summary>칸 아래의 설명. 빈 글이면 자리를 차지하지 않는다.</summary>
        private static void ShowHint(TextBlock hint, string text)
        {
            hint.Text = text;
            hint.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnFixField(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is FieldFix fix)) return;
            if (_shownNode is NodeModel node && _properties.Any(r => r.Warnings.Any(w => w.Fixes.Contains(fix))))
            {
                foreach (var row in _properties)
                    if (fix.Changes.TryGetValue(row.Info.Name, out var value)) node.SetText(row.Info, value);
                MarkDirty();
                ShowSelectedNode();
                FlowCanvas.Redraw();
                return;
            }

            if (fix.Property == "tag") TriggerTagBox.Text = fix.Value;
            else if (fix.Property == "item") TriggerItemBox.Text = fix.Value;
            else if (fix.Property == "also") TriggerAlsoBox.Text = fix.Value;
            ApplyTrigger();
        }

        // ── 트리거

        private void ShowTrigger()
        {
            var trigger = _editing?.Trigger ?? new TriggerSpec();
            TriggerKindBox.SelectedItem = TriggerKindBox.Items.Cast<Choice<TriggerKind>>().First(c => c.Value == trigger.Kind);
            TriggerTagBox.Text = trigger.Tag ?? string.Empty;
            TriggerItemBox.Text = trigger.Item ?? string.Empty;
            TriggerOpBox.SelectedItem = TriggerOpBox.Items.Cast<Choice<string>>().FirstOrDefault(c => c.Value == Condition.Normalize(trigger.Op));
            TriggerValueBox.Text = trigger.Value ?? string.Empty;
            TriggerAlsoBox.Text = trigger.Also ?? string.Empty;
            TriggerMatchBox.SelectedItem = TriggerMatchBox.Items.Cast<Choice<string>>().FirstOrDefault(c => c.Value == MatchOf(trigger.Match));
            TriggerIntervalBox.Text = trigger.IntervalMs.ToString(CultureInfo.InvariantCulture);
            TriggerAnySourceBox.IsChecked = trigger.AnySource;
            TriggerQueueBox.IsChecked = trigger.QueueWhileRunning;
            TriggerTagLabel.Text = UsesIoNames ? "태그(블록 또는 IOName)" : "태그(블록)";
            EnableTriggerFields(trigger.Kind);
            ShowFieldWarnings();
        }

        private void EnableTriggerFields(TriggerKind kind)
        {
            var write = kind == TriggerKind.Write;
            TriggerTagBox.IsEnabled = write;
            TriggerItemBox.IsEnabled = write;
            TriggerOpBox.IsEnabled = write;
            TriggerValueBox.IsEnabled = write;
            TriggerAlsoBox.IsEnabled = write;
            TriggerMatchBox.IsEnabled = write;
            TriggerAnySourceBox.IsEnabled = write;
            TriggerIntervalBox.IsEnabled = kind == TriggerKind.Interval;
            TriggerQueueBox.IsEnabled = write || kind == TriggerKind.Manual;
        }

        /// <summary>태그 칸에서 항목 줄을 고르면 항목 칸도 채운다. 트리거에는 두 값이 한 번에 들어간다.</summary>
        private void OnTriggerTagPicked(object sender, TagPickedEventArgs e) =>
            TriggerItemBox.Text = ItemFor(e.Match, TriggerItemBox.Text);

        /// <summary>태그를 고른 뒤 항목 칸에 둘 글: 고른 항목, 없으면 새 블록에도 있는 지금 항목, 아니면 빈 글.</summary>
        private static string ItemFor(TagMatch match, string current) =>
            match.Item != null ? match.Item.Name : match.Block.FindItem(current) != null ? current : string.Empty;

        private void OnTriggerChanged(object sender, RoutedEventArgs e)
        {
            if (_loading || _editing is null) return;
            ApplyTrigger();
        }

        private void ApplyTrigger()
        {
            if (_editing is null || _loading) return;
            var trigger = _editing.Trigger.Clone();
            trigger.Kind = (TriggerKindBox.SelectedItem as Choice<TriggerKind>)?.Value ?? TriggerKind.Manual;
            trigger.Tag = Blank(TriggerTagBox.Text);
            trigger.Item = Blank(TriggerItemBox.Text);
            trigger.Op = (TriggerOpBox.SelectedItem as Choice<string>)?.Value ?? "eq";
            trigger.Value = Blank(TriggerValueBox.Text);
            trigger.Also = Blank(TriggerAlsoBox.Text);
            trigger.Match = (TriggerMatchBox.SelectedItem as Choice<string>)?.Value ?? ConditionList.All;
            trigger.AnySource = TriggerAnySourceBox.IsChecked == true;
            trigger.QueueWhileRunning = TriggerQueueBox.IsChecked == true;
            if (int.TryParse(TriggerIntervalBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval) && interval > 0)
                trigger.IntervalMs = interval;
            else
                TriggerIntervalBox.Text = trigger.IntervalMs.ToString(CultureInfo.InvariantCulture);

            EnableTriggerFields(trigger.Kind);
            if (trigger.Describe() == _editing.Trigger.Describe() && trigger.AnySource == _editing.Trigger.AnySource && trigger.IntervalMs == _editing.Trigger.IntervalMs &&
                trigger.QueueWhileRunning == _editing.Trigger.QueueWhileRunning)
                return;
            _editing.Trigger = trigger;
            MarkDirty();
            ShowFieldWarnings();
            var problem = trigger.Problem();
            if (problem != null) Notify(NoticeLevel.Warning, "트리거: " + problem);
        }

        private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text!.Trim();

        /// <summary>파일의 조건 묶기 글을 all·any로. 모르는 글이면 all로 보인다(트리거 검사가 알린다).</summary>
        private static string MatchOf(string? match)
        {
            try
            {
                return ConditionList.NormalizeMatch(match);
            }
            catch (FormatException)
            {
                return ConditionList.All;
            }
        }

        // ── 노드

        private NodeModel? SelectedNode => FlowCanvas.SelectedNodeId is string id ? _editing?.FindNode(id) : null;

        private string NodeName(string nodeId)
        {
            var node = _editing?.FindNode(nodeId);
            return node is null || string.IsNullOrWhiteSpace(node.Label) ? nodeId : node.Label + " (" + nodeId + ")";
        }

        private void ShowSelectedNode()
        {
            var wasLoading = _loading;
            _loading = true;
            try
            {
                var node = SelectedNode;
                _shownNode = node;
                foreach (var row in _properties) row.PropertyChanged -= OnPropertyRowChanged;
                _properties.Clear();

                NodeEmptyText.Visibility = node is null ? Visibility.Visible : Visibility.Collapsed;
                NodeDetails.Visibility = node is null ? Visibility.Collapsed : Visibility.Visible;
                NodeLabelBox.Text = node?.Label ?? string.Empty;
                NodeJoinBox.SelectedItem = node is null ? null : NodeJoinBox.Items.Cast<Choice<WorkflowJoinPolicy>>().FirstOrDefault(c => c.Value == node.JoinPolicy);
                ShowNodeHeader();
                if (node?.Type != null)
                {
                    foreach (var property in node.Type.Properties)
                    {
                        var row = new PropertyRow(property, node.GetText(property.Name)) { NodeTag = node.GetText("tag") };
                        row.CatalogSource = () => EditingCatalog;
                        if (row.Info.Kind == NodePropertyKind.Tag && UsesIoNames) row.Note = " · IOName도 가능";
                        row.PropertyChanged += OnPropertyRowChanged;
                        _properties.Add(row);
                    }

                    foreach (var row in _properties.Where(r => r.Info.TagProperty != null))
                    {
                        var tag = _properties.First(r => r.Info.Name == row.Info.TagProperty);
                        row.BlockSource = () => tag.Value;
                    }
                }

                ShowFieldWarnings();
                ShowPorts();
                EdgeHintText.Text = node is null
                    ? "캔버스에서 노드를 고른 뒤 나가는 연결 추가"
                    : NodeName(node.Id) + "에서 나가는 연결. 연결 없는 포트의 갈래는 거기서 끝.";
                EdgePortBox.ItemsSource = node?.OutputPorts ?? (IReadOnlyList<string>)Array.Empty<string>();
                EdgePortBox.SelectedIndex = node is null ? -1 : 0;
                EdgeTargetBox.ItemsSource = _editing?.Nodes.Where(n => n != node).Select(n => n.Id).ToList() ?? new List<string>();
                ShowEdges();
                if (node != null && InspectorTabs.SelectedIndex == 1) InspectorTabs.SelectedIndex = 0;
            }
            finally
            {
                _loading = wasLoading;
            }
        }

        private void ShowNodeHeader()
        {
            var node = _shownNode;
            if (node is null) return;
            NodeIconText.Data = EmulatorIcons.Of(IconGlyphs.OfNodeType(node.TypeId));
            NodeTitleText.Text = string.IsNullOrWhiteSpace(node.Label) ? node.Id : node.Label;
            NodeIdText.Text = node.Id;
            NodeTypeText.Text = node.Type is null ? "알 수 없는 노드 형식 " + node.TypeId : node.Type.DisplayName + "  (" + node.TypeId + ")";
            NodeDescriptionText.Text = node.Type?.Description ?? string.Empty;
        }

        private void ShowPorts()
        {
            var node = _shownNode;
            PortList.ItemsSource = node is null || _editing is null
                ? new List<PortRow>()
                : node.OutputPorts.Select(p => new PortRow(p, _editing.Edges.Where(e => e.FromNode == node.Id && e.FromPort == p).Select(e => NodeName(e.ToNode)))).ToList();
        }

        private void ShowEdges()
        {
            var node = _shownNode;
            EdgeList.ItemsSource = node is null || _editing is null
                ? new List<EdgeModel>()
                : _editing.Edges.Where(e => e.FromNode == node.Id || e.ToNode == node.Id).ToList();
        }

        private void OnShowNodeTypes(object sender, RoutedEventArgs e)
        {
            // 화면보다 길면 WPF가 아래를 잘라 버린다. 낮은 화면에서도 끝 항목까지 스크롤로 간다.
            NodeTypeScroll.MaxHeight = Math.Min(560, SystemParameters.WorkArea.Height * 0.6);
            AddNodePopup.IsOpen = true;
        }

        private void OnAddNodeOfType(object sender, RoutedEventArgs e)
        {
            AddNodePopup.IsOpen = false;
            if (_editing is null || !((sender as FrameworkElement)?.DataContext is NodeTypeChoice choice)) return;
            var type = choice.Info;
            var from = _shownNode;
            var x = from != null ? from.X + WorkflowCanvas.NodeWidth + 70 : _editing.Nodes.Select(n => n.X + WorkflowCanvas.NodeWidth + 70).DefaultIfEmpty(40).Max();
            var y = from?.Y ?? 40;
            while (_editing.Nodes.Any(n => Math.Abs(n.X - x) < 20 && Math.Abs(n.Y - y) < WorkflowCanvas.NodeHeight)) y += WorkflowCanvas.NodeHeight + 40;
            var node = _editing.AddNode(type, x, y);

            // 고른 노드에서 비어 있는 첫 출력 포트를 새 노드로 잇는다.
            if (from != null)
            {
                var port = from.OutputPorts.FirstOrDefault(p => !_editing.Edges.Any(ed => ed.FromNode == from.Id && ed.FromPort == p));
                if (port != null) _editing.Edges.Add(new EdgeModel(_editing.NewEdgeId(), from.Id, port, node.Id));
            }

            MarkDirty();
            FlowCanvas.Redraw();
            FlowCanvas.Select(node.Id);
            FlowCanvas.ScrollToNode(node.Id);
        }

        private void OnDeleteNode(object sender, RoutedEventArgs e)
        {
            var node = _shownNode;
            if (_editing is null || node is null) return;
            _editing.RemoveNode(node.Id);
            MarkDirty();
            FlowCanvas.Select(null);
            FlowCanvas.Redraw();
        }

        private void OnNodeLabelChanged(object sender, RoutedEventArgs e)
        {
            if (!_loading) ApplyNodeLabel();
        }

        private void ApplyNodeLabel()
        {
            var node = _shownNode;
            if (node is null || _loading) return;
            var label = Blank(NodeLabelBox.Text);
            if (label == node.Label) return;
            node.Label = label;
            MarkDirty();
            ShowNodeHeader();
            FlowCanvas.Redraw();
        }

        private void OnNodeJoinChanged(object sender, SelectionChangedEventArgs e)
        {
            var node = _shownNode;
            if (_loading || node is null || !(NodeJoinBox.SelectedItem is Choice<WorkflowJoinPolicy> choice) || choice.Value == node.JoinPolicy) return;
            node.JoinPolicy = choice.Value;
            MarkDirty();
        }

        /// <summary>노드의 태그 칸에서 골랐다. 항목 줄이면 항목 칸을 채우고, 블록 줄이면(항목이 여럿이면) 항목 칸으로 넘어간다.</summary>
        private void OnTagPicked(object sender, TagPickedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is PropertyRow row) || row.Info.Kind != NodePropertyKind.Tag) return;
            var item = _properties.FirstOrDefault(r => r.Info.TagProperty == row.Info.Name);
            if (item is null) return;
            item.Value = ItemFor(e.Match, item.Value);
            if (e.Match.Item is null && e.Match.Block.Items.Count > 1 && PropertyItems.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement container)
                Dispatcher.BeginInvoke(new Action(() => container.MoveFocus(new TraversalRequest(FocusNavigationDirection.First))));
        }

        private void OnPropertyRowChanged(object? sender, PropertyChangedEventArgs e)
        {
            var node = _shownNode;
            if (_loading || node is null || e.PropertyName != nameof(PropertyRow.Value) || !(sender is PropertyRow row)) return;
            if (row.Value == node.GetText(row.Info.Name))
            {
                row.Error = null;
                return;
            }

            try
            {
                node.SetText(row.Info, row.Value);
            }
            catch (FormatException ex)
            {
                // 고칠 수 있게 친 글은 두고, 칸 아래에 이유를 보인다(모델은 앞 값 그대로).
                row.Error = ex.Message;
                return;
            }

            row.Error = null;
            MarkDirty();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                row.Reset(node.GetText(row.Info.Name));
                ShowFieldWarnings();
                FlowCanvas.Redraw();
            }));
        }

        // ── 연결

        private void OnAddEdge(object sender, RoutedEventArgs e)
        {
            var node = _shownNode;
            if (_editing is null || node is null || !(EdgePortBox.SelectedItem is string port) || !(EdgeTargetBox.SelectedItem is string target)) return;
            if (_editing.Edges.Any(ed => ed.FromNode == node.Id && ed.FromPort == port && ed.ToNode == target)) return;
            _editing.Edges.Add(new EdgeModel(_editing.NewEdgeId(), node.Id, port, target));
            MarkDirty();
            FlowCanvas.Redraw();
            ShowEdges();
            ShowPorts();
        }

        private void OnDeleteEdge(object sender, RoutedEventArgs e)
        {
            if (_editing is null || !((sender as FrameworkElement)?.DataContext is EdgeModel edge)) return;
            _editing.Edges.Remove(edge);
            MarkDirty();
            FlowCanvas.Redraw();
            ShowEdges();
            ShowPorts();
        }
    }
}
