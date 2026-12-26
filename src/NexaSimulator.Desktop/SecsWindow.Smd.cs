using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using NexaGEM.Abstractions;
using NexaOps.Common;
using NexaSimulator.Desktop.ViewModels;
using NexaSimulator.Secs;

namespace NexaSimulator.Desktop
{
    /// <summary>SECS 창: SMD 파일, 메시지 목록, 메시지 편집.</summary>
    public partial class SecsWindow
    {
        private SmdFile _smd = SmdFile.Create();
        private string? _smdPath;
        private bool _smdDirty;
        private SmdMessage? _message;
        private SmdItem? _item;

        /// <summary>본문 글을 고치고 아직 본문에 적용하지 않았는지.</summary>
        private bool _bodyTextPending;

        /// <summary>마지막으로 적용한 본문 글에서 적힌 개수와 내용이 달랐는지.</summary>
        private bool _bodyTextCountsDiffered;

        /// <summary>글 보기에 마지막으로 적어 준 본문 값(자리표시를 값으로 바꾼 것).</summary>
        private Item? _shownBody;

        /// <summary>지금 열어 둔 SMD.</summary>
        public SmdFile Smd => _smd;

        /// <summary>저장하지 않은 변경이 있는지.</summary>
        public bool IsSmdDirty => _smdDirty;

        private void InitSmd()
        {
            DirectionBox.ItemsSource = SmdMessage.Directions;
            ItemFormatBox.ItemsSource = SmdItem.Formats;
            NewItemFormatBox.ItemsSource = SmdItem.Formats;
            NewItemFormatBox.SelectedItem = "A";
            PresetBox.ItemsSource = SecsPresets.All;
            if (_layout["secs.bodyview"] == "text") TextViewButton.IsChecked = true;
            if (double.TryParse(_layout["secs.messages"], NumberStyles.Float, CultureInfo.InvariantCulture, out var width) && width >= MessageColumn.MinWidth)
                MessageColumn.Width = new GridLength(Math.Min(width, MessageColumn.MaxWidth));

            var last = _layout["secs.smd"];
            if (string.IsNullOrEmpty(last) || !File.Exists(last) || !OpenSmd(last!, quiet: true)) ShowSmd(SmdFile.Create(), null, dirty: false);
        }

        private void SaveSmdLayout()
        {
            _layout["secs.messages"] = Math.Round(MessageColumn.ActualWidth).ToString(CultureInfo.InvariantCulture);
            _layout["secs.smd"] = _smdPath;
            _layout["secs.bodyview"] = TextViewButton.IsChecked == true ? "text" : "items";
        }

        // ───── 파일 ─────

        /// <summary>SMD 파일을 연다. 읽지 못하면 알리고 거짓을 돌려준다.</summary>
        public bool OpenSmd(string path) => OpenSmd(path, quiet: false);

        private bool OpenSmd(string path, bool quiet)
        {
            try
            {
                ShowSmd(SmdFile.Load(path), Path.GetFullPath(path), dirty: false);
                if (quiet) return true;
                var opened = "SMD를 열었다: " + Path.GetFileName(path) + " (메시지 " + _smd.Messages.Count + "개)";
                var problems = SmdLint.Check(_smd).Where(p => !p.IsNote).ToList();
                if (problems.Count == 0) Notify(NoticeLevel.Info, opened);
                else Notify(NoticeLevel.Warning, opened + ". 정의에 고칠 곳이 " + problems.Count + "군데 있다.", ProblemLines(problems));
                return true;
            }
            catch (Exception ex) when (ex is SmdException || ex is IOException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Error, "SMD를 열지 못했다: " + Path.GetFileName(path), ex.Message);
                return false;
            }
        }

        private void ShowSmd(SmdFile file, string? path, bool dirty)
        {
            _smd = file;
            _smdPath = path;
            _smdDirty = dirty;
            _viewerStale = true;
            _sendLog?.SmdChanged();
            ScenarioPane.SmdChanged();
            ShowSmdName();
            RefreshMessages(file.Messages.FirstOrDefault());
        }

        private void ShowSmdName()
        {
            SmdNameText.Text = (_smdPath is null ? "새 SMD" : Path.GetFileName(_smdPath)) + (_smdDirty ? " *" : string.Empty);
            SmdChip.ToolTip = _smdPath;
        }

        /// <summary>SMD를 고쳤다고 적는다.</summary>
        private void Changed()
        {
            _viewerStale = true;
            _sendLog?.SmdChanged();
            ScenarioPane.SmdChanged();
            if (_smdDirty) return;
            _smdDirty = true;
            ShowSmdName();
        }

        /// <summary>저장 안 한 변경이 있으면 저장할지 묻는다. 그만두면 거짓.</summary>
        private bool ConfirmDiscardSmd()
        {
            // 적용하지 않은 본문 글도 변경이다. 읽지 못하는 글이면 그대로 두고 묻는다.
            var unreadable = _bodyTextPending && !ApplyBodyText();
            if (!_smdDirty && !unreadable) return true;
            var answer = AskSave("'" + (_smdPath is null ? "새 SMD" : Path.GetFileName(_smdPath)) + "'의 변경을 저장할까?");
            if (answer == MessageBoxResult.Cancel) return false;
            return answer != MessageBoxResult.Yes || SaveSmd(_smdPath);
        }

        private bool SaveSmd(string? path)
        {
            if (!ApplyPendingBodyText())
            {
                Notify(NoticeLevel.Error, "SMD를 저장하지 못했다. 본문 글을 읽지 못했다.", EditorErrorText.Text);
                return false;
            }

            if (path is null)
            {
                var dialog = new SaveFileDialog { Filter = SmdFilter, Title = "SMD 저장", FileName = "messages.smd", DefaultExt = ".smd", AddExtension = true };
                if (dialog.ShowDialog(DialogOwner) != true) return false;
                path = dialog.FileName;
            }

            try
            {
                _smd.Save(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Error, "SMD를 저장하지 못했다: " + Path.GetFileName(path), ex.Message);
                return false;
            }

            _smdPath = Path.GetFullPath(path);
            _smdDirty = false;
            ShowSmdName();
            Notify(NoticeLevel.Success, "SMD를 저장했다: " + Path.GetFileName(path));
            return true;
        }

        private void OnCheckSmd(object sender, RoutedEventArgs e) => CheckSmd();

        /// <summary>SMD 정의가 앞뒤가 맞는지 보고 알린다. 고칠 곳이 있으면 그 첫 메시지를 고른다. 찾은 것을 돌려준다.</summary>
        public IReadOnlyList<SmdProblem> CheckSmd()
        {
            if (!ApplyPendingBodyText())
            {
                Notify(NoticeLevel.Error, "SMD를 검사하지 못했다. 본문 글을 읽지 못했다.", EditorErrorText.Text);
                return new SmdProblem[0];
            }

            var found = SmdLint.Check(_smd);
            var problems = found.Where(p => !p.IsNote).ToList();
            var notes = found.Where(p => p.IsNote).ToList();
            var checkedText = "메시지 " + _smd.Messages.Count + "개를 검사했다. ";
            if (found.Count == 0)
            {
                Notify(NoticeLevel.Success, checkedText + "고칠 곳이 없다.");
                return found;
            }

            var title = checkedText + (problems.Count == 0 ? "고칠 곳은 없고 " : "고칠 곳이 " + problems.Count + "군데 있" + (notes.Count == 0 ? "다." : "고 ")) +
                        (notes.Count == 0 ? string.Empty : "알아 둘 것이 " + notes.Count + "건 있다.");
            var lines = ProblemLines(problems);
            if (notes.Count > 0) lines += (lines.Length > 0 ? "\n" : string.Empty) + "알아 둘 것:\n" + ProblemLines(notes);
            Notify(problems.Count == 0 ? NoticeLevel.Success : NoticeLevel.Warning, title, lines);

            var first = (problems.Count > 0 ? problems : notes)[0].Message;
            if (!MessageGrid.Items.Contains(first))
            {
                // 찾기에 걸러져 안 보이면 고를 수 없다.
                var before = _loading;
                _loading = true;
                MessageSearchBox.Text = string.Empty;
                OnlyMineBox.IsChecked = false;
                _loading = before;
                RefreshMessages(first);
            }
            else
            {
                MessageGrid.SelectedItem = first;
                MessageGrid.ScrollIntoView(first);
            }

            return found;
        }

        /// <summary>검사에서 찾은 것을 알림에 보일 줄로 적는다. 많으면 앞의 것만 적는다.</summary>
        private static string ProblemLines(IReadOnlyList<SmdProblem> problems)
        {
            const int Most = 12;
            var lines = problems.Take(Most).Select(p => p.ToString());
            if (problems.Count > Most) lines = lines.Concat(new[] { "… 외 " + (problems.Count - Most) + "건" });
            return string.Join("\n", lines);
        }

        private void OnNewSmd(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscardSmd()) return;
            ShowSmd(SmdFile.Create(), null, dirty: false);
            Notify(NoticeLevel.Info, "빈 SMD를 열었다.");
        }

        private void OnOpenSmd(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscardSmd()) return;
            var dialog = new OpenFileDialog { Filter = SmdFilter, Title = "SMD 열기" };
            if (dialog.ShowDialog(this) == true) OpenSmd(dialog.FileName);
        }

        private void OnSaveSmd(object sender, RoutedEventArgs e) => SaveSmd(_smdPath);

        private void OnSaveSmdAs(object sender, RoutedEventArgs e) => SaveSmd(null);

        // ───── 메시지 목록 ─────

        private void RefreshMessages(SmdMessage? select)
        {
            var search = MessageSearchBox.Text.Trim();
            MessageSearchHint.Visibility = MessageSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var role = SelectedRole();
            var words = search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var shown = _smd.Messages.Where(m =>
                (OnlyMineBox.IsChecked != true || m.IsSentBy(role)) &&
                words.All(w => (m.Name + " " + m.SxFy + " " + m.Description).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();

            var keep = select ?? _message;
            var before = _loading;
            _loading = true;
            try
            {
                MessageGrid.ItemsSource = shown;
                MessageGrid.SelectedItem = keep is not null && shown.Contains(keep) ? keep : shown.FirstOrDefault();
            }
            finally
            {
                _loading = before;
            }

            if (MessageGrid.SelectedItem is not null) MessageGrid.ScrollIntoView(MessageGrid.SelectedItem);
            MessageEmptyText.Text = shown.Count > 0 ? string.Empty
                : _smd.Messages.Count == 0 ? "메시지가 없다.\n아래 '표준 메시지 넣기'나 + 단추로 만들거나,\n로그 뷰어에서 로그로 SMD를 만든다."
                : "맞는 메시지가 없다.";
            ShowMessage(MessageGrid.SelectedItem as SmdMessage);
        }

        private void OnMessageFilterChanged(object sender, RoutedEventArgs e)
        {
            if (!_loading) RefreshMessages(null);
        }

        private void OnMessageSelected(object sender, SelectionChangedEventArgs e)
        {
            // 여러 줄을 고르는 동안에는 처음 고른 메시지를 그대로 보인다(적던 것을 버리지 않게).
            var message = MessageGrid.SelectedItem as SmdMessage;
            if (!_loading && !ReferenceEquals(message, _message)) ShowMessage(message);
        }

        /// <summary>표에서 고른 메시지들(표에 보이는 순서). 고른 줄이 없으면 편집 중인 메시지 하나.</summary>
        private List<SmdMessage> SelectedMessages()
        {
            var picked = MessageGrid.SelectedItems.Cast<SmdMessage>().ToList();
            if (picked.Count == 0 && _message is not null) picked.Add(_message);
            var order = MessageGrid.Items.Cast<SmdMessage>().ToList();
            return picked.OrderBy(m => order.IndexOf(m)).ToList();
        }

        private void OnMessageDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // 줄을 두 번 누르면 보낸다. 머리글이나 빈 곳은 아니다.
            if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(MessageGrid, source) is DataGridRow && IsConnected) OnSend(sender, e);
        }

        private const string NewMessageName = "NewMessage";

        private void OnAddMessage(object sender, RoutedEventArgs e)
        {
            var message = _smd.Add(_smd.UniqueName(NewMessageName), 1, 1, true, SelectedRole() == EquipmentRole.Host ? "H->E" : "H<-E");
            AfterMessageAdded(message, "빈 메시지 추가됨. 종류 선택 필요.");
            KindBox.Input.Focus();
        }

        private void OnPresetPicked(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !(PresetBox.SelectedItem is SecsPreset preset)) return;
            _loading = true;
            PresetBox.SelectedIndex = -1;
            _loading = false;
            AfterMessageAdded(preset.AddTo(_smd), "표준 메시지를 넣었다: " + preset.Label + " — 본문 값은 예시다.");
        }

        private void OnCopyMessage(object sender, RoutedEventArgs e)
        {
            var picked = SelectedMessages();
            if (picked.Count == 0) return;
            SmdMessage copy = picked[0];
            foreach (var message in picked) copy = _smd.AddCopy(message, _smd.UniqueName(message.Name));
            AfterMessageAdded(copy, picked.Count == 1 ? "메시지 복사됨." : "메시지 " + Text(picked.Count) + "개 복사됨.");
        }

        private void AfterMessageAdded(SmdMessage message, string notice)
        {
            Changed();
            // 찾기에 걸러져 새 메시지가 안 보이면 안 된다.
            var before = _loading;
            _loading = true;
            MessageSearchBox.Text = string.Empty;
            if (!message.IsSentBy(SelectedRole())) OnlyMineBox.IsChecked = false;
            _loading = before;
            RefreshMessages(message);
            Notify(NoticeLevel.Info, notice);
        }

        private void OnDeleteMessage(object sender, RoutedEventArgs e)
        {
            var picked = SelectedMessages();
            if (picked.Count == 0) return;
            const int Named = 5;
            var question = picked.Count == 1
                ? "'" + picked[0].Name + "'(" + picked[0].SxFy + ") 삭제?"
                : "메시지 " + Text(picked.Count) + "개 삭제?\n" + string.Join(", ", picked.Take(Named).Select(m => m.Name))
                    + (picked.Count > Named ? " 외 " + Text(picked.Count - Named) + "개" : string.Empty);
            if (!AskYesNo(question, "메시지 삭제")) return;

            // 지운 자리 바로 아래 줄을 고른다. 없으면 남은 것 가운데 마지막 줄.
            var shown = MessageGrid.Items.Cast<SmdMessage>().ToList();
            var last = picked.Max(m => shown.IndexOf(m));
            var next = shown.Skip(last + 1).FirstOrDefault() ?? shown.LastOrDefault(m => !picked.Contains(m));
            foreach (var message in picked) _smd.Remove(message);
            _message = null;
            Changed();
            RefreshMessages(next);
            Notify(NoticeLevel.Info, picked.Count == 1 ? "메시지 삭제됨: " + picked[0].Name : "메시지 " + Text(picked.Count) + "개 삭제됨.");
        }

        // ───── 메시지 편집 ─────

        private void ShowMessage(SmdMessage? message)
        {
            // 떠나는 메시지에 적용하지 않은 본문 글이 있으면 적용한다. 읽지 못하면 버리고 알린다.
            if (_bodyTextPending && _message is not null && !ReferenceEquals(_message, message) && _smd.Messages.Contains(_message))
            {
                var name = _message.Name;
                if (!ApplyBodyText()) Notify(NoticeLevel.Warning, "'" + name + "'의 본문 글은 읽지 못해 버렸다.", EditorErrorText.Text);
            }

            _bodyTextPending = false;
            _message = message;
            EditorPanel.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
            EditorEmptyPanel.Visibility = message is null ? Visibility.Visible : Visibility.Collapsed;
            ShowEditorError(null);
            if (message is null)
            {
                _item = null;
                return;
            }

            ShowHeader(message);
            RefreshItems(message.Body);
            RefreshBodyText();
            ShowSendHint();
        }

        private void ShowHeader(SmdMessage message)
        {
            var before = _loading;
            _loading = true;
            try
            {
                NameBox.Text = message.Name;
                DescriptionBox.Text = message.Description;
                KindBox.Show(message.Stream, message.Function);
                var direction = message.Direction.Replace(" ", string.Empty);
                DirectionBox.SelectedItem = SmdMessage.Directions.Contains(direction) ? direction : null;
                WaitBox.IsChecked = message.Wait;
                AutoReplyCheck.IsChecked = message.AutoReply;
                NoLoggingCheck.IsChecked = message.NoLogging;
                MessageDelayBox.Text = Text(message.ReplyDelayMs);
            }
            finally
            {
                _loading = before;
            }
        }

        /// <summary>
        /// 종류를 골랐다. 이름을 아는 종류면 W와 방향도 그 종류에 맞춘다.
        /// 막 만든 빈 메시지면 이름, 설명, 본문 예시까지 채운다.
        /// </summary>
        private void OnKindChanged(object? sender, EventArgs e)
        {
            if (_loading || _message is null) return;
            var message = _message;
            var fresh = message.Body is null && !_bodyTextPending && message.Description.Length == 0 && message.Name.StartsWith(NewMessageName, StringComparison.Ordinal);
            if (!fresh && message.Stream == KindBox.Stream && message.Function == KindBox.Function) return;
            var bodyAdded = false;
            message.Stream = KindBox.Stream;
            message.Function = KindBox.Function;
            var kind = SecsKinds.Find(KindBox.Stream, KindBox.Function);
            if (kind is null)
            {
                if (!message.IsPrimary) message.Wait = false;
            }
            else
            {
                message.Wait = kind.Wait;
                message.Direction = kind.Direction;
                if (fresh)
                {
                    message.Name = _smd.UniqueName(kind.Key);
                    message.Description = kind.Name;
                    bodyAdded = SecsPresets.Find(kind.Stream, kind.Function)?.FillBody(message) == true;
                }
            }

            ShowEditorError(null);
            ShowHeader(message);
            if (bodyAdded)
            {
                RefreshItems(message.Body);
                RefreshBodyText();
                Notify(NoticeLevel.Info, "본문 예시 추가: " + kind!.SxFy + " " + kind.Name + ". 값 확인 필요.");
            }

            AfterHeaderChanged();
        }

        private void OnKindRejected(object? sender, EventArgs e)
        {
            if (!_loading && _message is not null) ShowEditorError("메시지 종류를 찾지 못함: " + KindBox.Input.Text.Trim() + ". 목록에서 고르거나 S6F11처럼 입력(Stream 0~127, Function 0~255).");
        }

        private void OnHeaderEdited(object sender, RoutedEventArgs e)
        {
            if (_loading || _message is null) return;
            var message = _message;
            var changed = false;
            Apply(() =>
            {
                var name = NameBox.Text.Trim();
                if (name != message.Name)
                {
                    if (_smd.Messages.Any(m => m != message && string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)))
                        throw new SmdException("같은 이름의 메시지가 이미 있다: " + name);
                    message.Name = name;
                    changed = true;
                }

                if (DirectionBox.SelectedItem is string direction && direction != message.Direction)
                {
                    message.Direction = direction;
                    changed = true;
                }

                if (DescriptionBox.Text != message.Description)
                {
                    message.Description = DescriptionBox.Text;
                    changed = true;
                }

                changed |= SetFlag(WaitBox, message.Wait, v => message.Wait = v);
                changed |= SetFlag(AutoReplyCheck, message.AutoReply, v => message.AutoReply = v);
                changed |= SetFlag(NoLoggingCheck, message.NoLogging, v => message.NoLogging = v);
                var delayText = MessageDelayBox.Text.Trim();
                if (!int.TryParse(delayText.Length == 0 ? "0" : delayText, NumberStyles.None, CultureInfo.InvariantCulture, out var delay) || delay > SmdMessage.MaxReplyDelayMs)
                    throw new SmdException("응답 지연은 0부터 " + SmdMessage.MaxReplyDelayMs + "까지의 수(밀리초)여야 한다.");
                if (delay != message.ReplyDelayMs)
                {
                    message.ReplyDelayMs = delay;
                    changed = true;
                }
            });
            if (changed) AfterHeaderChanged();
        }

        private void AfterHeaderChanged()
        {
            Changed();
            var before = _loading;
            _loading = true;
            MessageGrid.Items.Refresh();
            _loading = before;
            ShowSendHint();
        }

        private static bool SetFlag(CheckBox box, bool current, Action<bool> set)
        {
            var value = box.IsChecked == true;
            if (value == current) return false;
            set(value);
            return true;
        }

        /// <summary>편집을 적용한다. 값이 틀리면 까닭을 편집 칸 아래에 보이고 거짓을 돌려준다.</summary>
        private bool Apply(Action change)
        {
            try
            {
                change();
                ShowEditorError(null);
                return true;
            }
            catch (Exception ex) when (ex is SmdException || ex is FormatException || ex is OverflowException)
            {
                ShowEditorError(ex.Message);
                return false;
            }
        }

        private void ShowEditorError(string? text)
        {
            EditorErrorText.Text = text ?? string.Empty;
            EditorErrorText.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        }

        // ───── 본문 항목 ─────

        private void RefreshItems(SmdItem? select)
        {
            var rows = SecsItemRow.Flatten(_message?.Body);
            var before = _loading;
            _loading = true;
            try
            {
                ItemGrid.ItemsSource = rows;
                ItemGrid.SelectedItem = rows.FirstOrDefault(r => r.Item == select);
            }
            finally
            {
                _loading = before;
            }

            ItemEmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (ItemGrid.SelectedItem is not null) ItemGrid.ScrollIntoView(ItemGrid.SelectedItem);
            ShowItem((ItemGrid.SelectedItem as SecsItemRow)?.Item);
        }

        private void OnItemSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!_loading) ShowItem((ItemGrid.SelectedItem as SecsItemRow)?.Item);
        }

        private void ShowItem(SmdItem? item)
        {
            _item = item;
            ItemPanel.IsEnabled = item is not null;
            DuplicateItemButton.IsEnabled = item?.Parent is not null;
            MoveItemUpButton.IsEnabled = item?.Parent is not null;
            MoveItemDownButton.IsEnabled = item?.Parent is not null;
            DeleteItemButton.IsEnabled = item is not null;
            var before = _loading;
            _loading = true;
            try
            {
                ItemFormatBox.SelectedItem = item?.Format;
                ItemNameBox.Text = item?.Name ?? string.Empty;
                ItemCountBox.Text = item?.Count is int count ? Text(count) : string.Empty;
                ItemFixedBox.IsChecked = item?.Fixed == true;
                ItemValueBox.Text = item?.Value ?? string.Empty;
                ItemValueBox.IsEnabled = item is not null && !item.IsList;
                ItemCountBox.IsEnabled = item is not null && !item.IsList;
                ItemHintText.Text = item is null ? "본문에서 항목을 고르면 여기서 고친다." : HintFor(item.Format);
            }
            finally
            {
                _loading = before;
            }
        }

        private static string HintFor(string format)
        {
            switch (format)
            {
                case "L": return "리스트. '고정'을 끄고 항목을 하나만 두면 그 항목이 되풀이되는 가변 리스트로 본다. 로그에서 만든 가변 리스트는 항목이 여럿이어도 되풀이로 본다.";
                case "A":
                case "J": return "글자 그대로 적는다.";
                case "B": return "바이트를 빈칸으로 나눠 적는다. 예: 0x00 0xFF 또는 0 255";
                case "BOOLEAN": return "True나 False를 빈칸으로 나눠 적는다.";
                case "X": return "형식이 정해지지 않은 항목. 보낼 때는 글자(A)로 보낸다.";
                default: return "수를 빈칸으로 나눠 적는다. 예: 1 2 3";
            }
        }

        private void OnItemEdited(object sender, RoutedEventArgs e)
        {
            if (_loading || _item is null) return;
            var item = _item;
            var structure = false;
            var changed = false;
            Apply(() =>
            {
                if (ItemFormatBox.SelectedItem is string format && format != item.Format)
                {
                    item.Format = format;
                    structure = true;
                    changed = true;
                    return; // 형식을 바꾸면 값 칸이 달라진다. 나머지는 다시 보인 뒤에 고친다.
                }

                var name = ItemNameBox.Text.Trim();
                if (name != item.Name)
                {
                    item.Name = name;
                    changed = true;
                }

                if (item.Fixed != (ItemFixedBox.IsChecked == true))
                {
                    item.Fixed = ItemFixedBox.IsChecked == true;
                    changed = true;
                }

                if (!item.IsList)
                {
                    var countText = ItemCountBox.Text.Trim();
                    int? count = null;
                    if (countText.Length > 0)
                    {
                        if (!int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)) throw new SmdException("개수는 0 이상의 수여야 한다.");
                        count = parsed;
                    }

                    if (count != item.Count)
                    {
                        item.Count = count;
                        changed = true;
                    }

                    if (ItemValueBox.Text != item.Value)
                    {
                        item.Value = ItemValueBox.Text;
                        changed = true;
                    }

                    item.ToItem(); // 값이 형식에 맞는지 본다. 틀리면 까닭을 보인다.
                }
            });
            if (!changed) return;

            Changed();
            if (structure) RefreshItems(item);
            RefreshBodyText();
        }

        private void OnAddItem(object sender, RoutedEventArgs e)
        {
            if (_message is null) return;
            var format = NewItemFormatBox.SelectedItem as string ?? "A";
            SmdItem? added = null;
            if (!Apply(() =>
                {
                    var body = _message.Body;
                    if (body is null)
                    {
                        added = _message.SetBody(format);
                        return;
                    }

                    var target = _item ?? body;
                    if (target.IsList)
                    {
                        added = target.Add(format);
                        return;
                    }

                    var parent = target.Parent ?? throw new SmdException("맨 위 항목이 리스트가 아니라 항목을 더 넣을 수 없다. 맨 위 항목의 형식을 L로 바꾼다.");
                    var after = parent.Children.IndexOf(target);
                    added = parent.Add(format);
                    while (parent.Children.IndexOf(added) > after + 1) parent.Move(added, -1);
                }))
                return;

            Changed();
            RefreshItems(added);
            RefreshBodyText();
            // 넣은 항목의 값을 바로 적게 한다.
            EditItemValue();
        }

        private void OnDuplicateItem(object sender, RoutedEventArgs e)
        {
            if (_item is null) return;
            SmdItem? copy = null;
            if (!Apply(() => copy = _item.Duplicate())) return;
            Changed();
            RefreshItems(copy);
            RefreshBodyText();
        }

        private void OnMoveItemUp(object sender, RoutedEventArgs e) => MoveItem(-1);

        private void OnMoveItemDown(object sender, RoutedEventArgs e) => MoveItem(1);

        private void MoveItem(int step)
        {
            if (_item?.Parent is null || !_item.Parent.Move(_item, step)) return;
            Changed();
            RefreshItems(_item);
            RefreshBodyText();
        }

        private void OnDeleteItem(object sender, RoutedEventArgs e)
        {
            if (_message is null || _item is null) return;
            var parent = _item.Parent;
            if (parent is null) _message.SetBody((string?)null);
            else parent.Remove(_item);
            Changed();
            RefreshItems(parent);
            RefreshBodyText();
            ShowEditorError(null);
        }

        // ───── 본문을 글로 ─────

        private void RefreshBodyText()
        {
            var before = _loading;
            _loading = true;
            try
            {
                var body = _message?.Body;
                if (body is null)
                {
                    BodyTextBox.Text = string.Empty;
                }
                else
                {
                    try
                    {
                        var shown = body.ToItem();
                        BodyTextBox.Text = SmlText.Write(shown, body);
                        _shownBody = shown;
                    }
                    catch (SmdException)
                    {
                        // 값이 틀린 동안에는 앞의 글을 그대로 둔다(까닭은 편집 칸 아래에 보인다).
                    }
                }

                _bodyTextPending = false;
                ApplyBodyTextButton.IsEnabled = false;
            }
            finally
            {
                _loading = before;
            }
        }

        private void OnBodyTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_loading || _message is null) return;
            _bodyTextPending = true;
            ApplyBodyTextButton.IsEnabled = true;
        }

        private void OnBodyTextKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            e.Handled = true;
            if (ApplyBodyTextButton.IsEnabled) OnApplyBodyText(sender, e);
        }

        private void OnApplyBodyText(object sender, RoutedEventArgs e)
        {
            // 개수 표기가 내용과 달랐으면 적용하면서 이미 알렸다.
            if (ApplyBodyText() && !_bodyTextCountsDiffered) Notify(NoticeLevel.Info, "글을 본문에 적용했다.");
        }

        /// <summary>적용하지 않은 본문 글이 있으면 적용한다. 읽지 못하면 까닭을 보이고 거짓을 돌려준다.</summary>
        private bool ApplyPendingBodyText() => !_bodyTextPending || ApplyBodyText();

        /// <summary>적은 글로 본문을 바꾼다. 읽지 못하면 본문을 그대로 두고 까닭을 보이고 거짓을 돌려준다.</summary>
        private bool ApplyBodyText()
        {
            if (_message is null) return false;
            var text = BodyTextBox.Text.Trim();
            var countNotes = new List<string>();
            _bodyTextCountsDiffered = false;
            if (!Apply(() =>
                {
                    if (text.Length == 0)
                    {
                        _message.SetBody((Item?)null);
                        return;
                    }

                    NamedItem read;
                    try
                    {
                        read = SmlText.Read(text, countNotes);
                    }
                    catch (FormatException ex)
                    {
                        throw new SmdException("본문 글을 읽지 못했다: " + ex.Message, ex);
                    }

                    // 글에는 자리표시가 값으로 보인다. 고치지 않은 자리는 자리표시를 되살린다.
                    var before = _message.Body;
                    var after = _message.SetBody(read.Item, read);
                    SmdValues.KeepPlaceholders(before, _shownBody, after);
                }))
                return false;

            Changed();
            RefreshItems(_message.Body);
            RefreshBodyText();
            if (countNotes.Count > 0)
            {
                // 사양서나 로그에서 옮겨 적은 글이 앞뒤가 안 맞는다. 어느 쪽이 맞는지는 사람이 본다.
                _bodyTextCountsDiffered = true;
                Notify(NoticeLevel.Warning,
                    "글을 본문에 적용했다. 적힌 개수와 내용이 다른 곳이 " + countNotes.Count + "군데 있다(내용대로 읽었다).",
                    string.Join("\n", countNotes.Take(12)));
            }

            return true;
        }

        private void OnBodyViewChanged(object sender, RoutedEventArgs e)
        {
            // XAML을 읽는 중에도 온다(IsChecked="True"). 아직 없는 부품은 건드리지 않는다.
            if (ItemsView is null || TextView is null || ItemTools is null || ApplyBodyTextButton is null || TextViewButton is null) return;
            var text = TextViewButton.IsChecked == true;
            if (!text && !ApplyPendingBodyText())
            {
                // 글을 읽지 못했다. 글 보기에 남아 까닭을 보인다.
                TextViewButton.IsChecked = true;
                return;
            }

            ItemsView.Visibility = text ? Visibility.Collapsed : Visibility.Visible;
            ItemTools.Visibility = text ? Visibility.Collapsed : Visibility.Visible;
            TextView.Visibility = text ? Visibility.Visible : Visibility.Collapsed;
            ApplyBodyTextButton.Visibility = text ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
