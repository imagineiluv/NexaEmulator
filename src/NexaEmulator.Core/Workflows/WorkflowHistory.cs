using System;
using System.Collections.Generic;
using System.Linq;

namespace NexaEmulator.Workflows
{
    /// <summary>
    /// 워크플로우 편집 되돌리기·다시 하기. 바뀔 때마다 모델 전체를 적어 둔다(작은 문서라 이게 가장 틀리지 않는다).
    /// 같은 열쇠로 잇달아 바꾸면(예: 이름 칸에 글자를 칠 때) 한 단계로 합친다.
    /// </summary>
    public sealed class WorkflowHistory
    {
        public const int DefaultLimit = 200;

        private readonly List<Entry> _states = new List<Entry>();
        private readonly int _limit;
        private int _index;
        private int _saved;
        private bool _canMerge;

        public WorkflowHistory(WorkflowModel model, int limit = DefaultLimit)
        {
            if (model is null) throw new ArgumentNullException(nameof(model));
            if (limit < 2) throw new ArgumentOutOfRangeException(nameof(limit), "2 이상이어야 한다.");
            _limit = limit;
            _states.Add(new Entry(model.Snapshot(), null));
        }

        public bool CanUndo => _index > 0;

        public bool CanRedo => _index < _states.Count - 1;

        /// <summary>마지막으로 저장한(또는 연) 내용과 같은 단계에 있다.</summary>
        public bool IsAtSaved => _index == _saved;

        /// <summary>적어 둔 단계 수(처음 상태 포함).</summary>
        public int Count => _states.Count;

        /// <summary>지금 단계를 저장한 내용으로 삼는다.</summary>
        public void MarkSaved()
        {
            _saved = _index;
            _canMerge = false;
        }

        /// <summary>
        /// 바뀐 뒤에 부른다. 앞 단계와 같으면 아무것도 하지 않고 false. 되돌린 뒤에 바꾸면 다시 하기 단계는 버린다.
        /// </summary>
        /// <param name="mergeKey">같은 열쇠로 잇달아 부르면 한 단계로 합친다. null이면 늘 새 단계.</param>
        public bool Record(WorkflowModel model, string? mergeKey = null)
        {
            if (model is null) throw new ArgumentNullException(nameof(model));
            var state = model.Snapshot();
            if (state.SequenceEqual(_states[_index].State)) return false;

            if (CanRedo)
            {
                _states.RemoveRange(_index + 1, _states.Count - _index - 1);
                if (_saved > _index) _saved = -1;
            }

            if (mergeKey != null && _canMerge && _index > 0 && _saved != _index && _states[_index].Key == mergeKey)
            {
                // 쳤다가 지워서 앞 단계와 같아졌으면 이 단계를 없앤다(저장한 내용과 같다고 보이게).
                if (state.SequenceEqual(_states[_index - 1].State))
                {
                    _states.RemoveAt(_index);
                    _index--;
                    _canMerge = false;
                }
                else
                {
                    _states[_index] = new Entry(state, mergeKey);
                }

                return true;
            }

            _states.Add(new Entry(state, mergeKey));
            _index++;
            if (_states.Count > _limit)
            {
                _states.RemoveAt(0);
                _index--;
                _saved--;
            }

            _canMerge = true;
            return true;
        }

        public bool Undo(WorkflowModel model) => Move(model, -1);

        public bool Redo(WorkflowModel model) => Move(model, +1);

        private bool Move(WorkflowModel model, int step)
        {
            if (model is null) throw new ArgumentNullException(nameof(model));
            var next = _index + step;
            if (next < 0 || next >= _states.Count) return false;
            model.Restore(_states[next].State);
            _index = next;
            _canMerge = false;
            return true;
        }

        private sealed class Entry
        {
            public Entry(byte[] state, string? key)
            {
                State = state;
                Key = key;
            }

            public byte[] State { get; }

            public string? Key { get; }
        }
    }
}
