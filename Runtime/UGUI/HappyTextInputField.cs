using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace HappyText.UGUI
{
    /// <summary>
    /// A text input field built on the HappyText pipeline: shaped, bidi-aware
    /// text with a caret that moves by grapheme clusters (one press of the
    /// arrow key steps over "é" or a family emoji, not over half of it) and
    /// word jumps that follow UAX #29 word boundaries.
    ///
    /// The field owns three children: the text label, an optional placeholder
    /// label, and the caret/selection graphic. Use
    /// <c>GameObject &gt; UI &gt; HappyText Input Field</c> to create one wired up.
    /// </summary>
    [AddComponentMenu("HappyText/HappyText Input Field")]
    public sealed class HappyTextInputField : Selectable,
        IUpdateSelectedHandler, IPointerClickHandler,
        IBeginDragHandler, IDragHandler, ISubmitHandler
    {
        [SerializeField] private HappyTextLabel _textComponent;
        [SerializeField] private HappyTextLabel _placeholder;
        [SerializeField] private HappyTextCaret _caret;

        [TextArea]
        [SerializeField] private string _text = string.Empty;

        [Tooltip("Enter inserts a newline instead of submitting.")]
        [SerializeField] private bool _multiline;

        [SerializeField] private bool _readOnly;

        [Tooltip("0 means unlimited.")]
        [SerializeField] private int _characterLimit;

        [SerializeField] private Color _caretColor = Color.white;
        [SerializeField] private float _caretWidth = 2f;
        [SerializeField] private float _caretBlinkRate = 1.7f;

        [SerializeField] private UnityEvent<string> _onValueChanged = new UnityEvent<string>();
        [SerializeField] private UnityEvent<string> _onSubmit = new UnityEvent<string>();

        private readonly List<Rect> _selectionRects = new List<Rect>();
        private readonly Event _processingEvent = new Event();
        private int _caretPosition;
        private int _selectionAnchor;
        private bool _focused;
        private float _blinkStart;
        private float _desiredCaretX = float.NaN;
        private bool _visualsDirty = true;

        public string text
        {
            get => _text;
            set
            {
                value ??= string.Empty;
                if (_text == value) return;
                _text = ApplyLimit(value);
                _caretPosition = _selectionAnchor = Mathf.Clamp(_caretPosition, 0, _text.Length);
                _visualsDirty = true;
                _onValueChanged.Invoke(_text);
            }
        }

        /// <summary>Caret index, in UTF-16 code units of <see cref="text"/>.</summary>
        public int caretPosition
        {
            get => _caretPosition;
            set => SetCaret(Mathf.Clamp(value, 0, _text.Length), extendSelection: false);
        }

        /// <summary>The other end of the selection; equal to the caret when nothing is selected.</summary>
        public int selectionAnchorPosition => _selectionAnchor;

        public bool isFocused => _focused;

        public bool readOnly
        {
            get => _readOnly;
            set => _readOnly = value;
        }

        public bool multiline
        {
            get => _multiline;
            set { _multiline = value; _visualsDirty = true; }
        }

        public HappyTextLabel textComponent => _textComponent;

        public UnityEvent<string> onValueChanged => _onValueChanged;

        public UnityEvent<string> onSubmit => _onSubmit;

        protected override void OnEnable()
        {
            base.OnEnable();
            _visualsDirty = true;
        }

        protected override void Start()
        {
            base.Start();
            EnsureCaretGraphic();
            _visualsDirty = true;
        }

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();
            _text ??= string.Empty;
            _visualsDirty = true;
        }
#endif

        private void LateUpdate()
        {
            if (_visualsDirty) UpdateVisuals();
            else if (_focused && _caretBlinkRate > 0f) UpdateCaretGeometry();
        }

        // ------------------------------------------------------------- selection

        public override void OnSelect(BaseEventData eventData)
        {
            base.OnSelect(eventData);
            Focus();
        }

        public override void OnDeselect(BaseEventData eventData)
        {
            base.OnDeselect(eventData);
            _focused = false;
            _visualsDirty = true;
        }

        /// <summary>Gives the field keyboard focus.</summary>
        public void ActivateInputField()
        {
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(gameObject);
            Focus();
        }

        /// <summary>Drops keyboard focus.</summary>
        public void DeactivateInputField()
        {
            _focused = false;
            _visualsDirty = true;
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject)
                EventSystem.current.SetSelectedGameObject(null);
        }

        /// <summary>Selects [<paramref name="anchor"/>, <paramref name="caret"/>).</summary>
        public void SetSelection(int anchor, int caret)
        {
            _selectionAnchor = Mathf.Clamp(anchor, 0, _text.Length);
            _caretPosition = Mathf.Clamp(caret, 0, _text.Length);
            _desiredCaretX = float.NaN;
            _visualsDirty = true;
        }

        public void SelectAll()
        {
            _selectionAnchor = 0;
            _caretPosition = _text.Length;
            _visualsDirty = true;
        }

        private void Focus()
        {
            _focused = true;
            _blinkStart = Time.unscaledTime;
            _visualsDirty = true;
        }

        public override void OnPointerDown(PointerEventData eventData)
        {
            base.OnPointerDown(eventData);
            if (!IsActive() || !IsInteractable()) return;

            ActivateInputField();
            SetCaret(IndexAt(eventData), extendSelection: false);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.clickCount == 2)
            {
                TextHitTest.GetWordAt(_text, Mathf.Min(_caretPosition, Mathf.Max(0, _text.Length - 1)),
                    out int start, out int end);
                _selectionAnchor = start;
                _caretPosition = end;
                _visualsDirty = true;
            }
            else if (eventData.clickCount >= 3)
            {
                SelectAll();
            }
        }

        public void OnBeginDrag(PointerEventData eventData) => SetCaret(IndexAt(eventData), extendSelection: true);

        public void OnDrag(PointerEventData eventData) => SetCaret(IndexAt(eventData), extendSelection: true);

        public void OnSubmit(BaseEventData eventData)
        {
            if (!_multiline) _onSubmit.Invoke(_text);
        }

        private int IndexAt(PointerEventData eventData)
        {
            if (_textComponent == null) return 0;
            return _textComponent.GetIndexAtScreenPoint(eventData.position, eventData.pressEventCamera);
        }

        // ----------------------------------------------------------- keyboard

        public void OnUpdateSelected(BaseEventData eventData)
        {
            if (!_focused) return;
            while (Event.PopEvent(_processingEvent))
            {
                if (_processingEvent.rawType == EventType.KeyDown)
                    HandleKey(_processingEvent);
            }
            eventData.Use();
        }

        private void HandleKey(Event keyEvent)
        {
            bool shift = (keyEvent.modifiers & EventModifiers.Shift) != 0;
            bool command = (keyEvent.modifiers & (EventModifiers.Control | EventModifiers.Command)) != 0;
            bool word = command || (keyEvent.modifiers & EventModifiers.Alt) != 0;
            _blinkStart = Time.unscaledTime;

            switch (keyEvent.keyCode)
            {
                case KeyCode.Backspace:
                    Backspace();
                    return;
                case KeyCode.Delete:
                    ForwardDelete();
                    return;
                case KeyCode.LeftArrow:
                    MoveHorizontally(-1, word, shift);
                    return;
                case KeyCode.RightArrow:
                    MoveHorizontally(1, word, shift);
                    return;
                case KeyCode.UpArrow:
                    MoveVertically(-1, shift);
                    return;
                case KeyCode.DownArrow:
                    MoveVertically(1, shift);
                    return;
                case KeyCode.Home:
                    SetCaret(LineEdge(toStart: true), shift);
                    return;
                case KeyCode.End:
                    SetCaret(LineEdge(toStart: false), shift);
                    return;
                case KeyCode.Escape:
                    DeactivateInputField();
                    return;
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    if (_multiline) Insert("\n");
                    else _onSubmit.Invoke(_text);
                    return;
                case KeyCode.A when command:
                    SelectAll();
                    return;
                case KeyCode.C when command:
                    Copy();
                    return;
                case KeyCode.X when command:
                    Copy();
                    if (!_readOnly) DeleteSelection();
                    return;
                case KeyCode.V when command:
                    Paste();
                    return;
                case KeyCode.Tab:
                    return; // navigation, not text
            }

            char character = keyEvent.character;
            if (command || character == 0 || character == '\t') return;
            if (character == '\n' || character == '\r')
            {
                if (_multiline) Insert("\n");
                return;
            }
            if (!char.IsControl(character)) Insert(character.ToString());
        }

        // ------------------------------------------------------------- editing

        private bool HasSelection => _caretPosition != _selectionAnchor;

        private void Insert(string value)
        {
            if (_readOnly || string.IsNullOrEmpty(value)) return;
            DeleteSelection(silent: true);

            string next = _text.Insert(_caretPosition, value);
            if (_characterLimit > 0 && next.Length > _characterLimit) return;

            _text = next;
            _caretPosition = _selectionAnchor = _caretPosition + value.Length;
            Changed();
        }

        private void Backspace()
        {
            if (_readOnly) return;
            if (HasSelection) { DeleteSelection(); return; }
            if (_caretPosition <= 0) return;

            int previous = TextHitTest.PreviousCaret(_text, _caretPosition);
            _text = _text.Remove(previous, _caretPosition - previous);
            _caretPosition = _selectionAnchor = previous;
            Changed();
        }

        private void ForwardDelete()
        {
            if (_readOnly) return;
            if (HasSelection) { DeleteSelection(); return; }
            if (_caretPosition >= _text.Length) return;

            int next = TextHitTest.NextCaret(_text, _caretPosition);
            _text = _text.Remove(_caretPosition, next - _caretPosition);
            Changed();
        }

        private void DeleteSelection(bool silent = false)
        {
            if (_readOnly || !HasSelection) return;
            int start = Mathf.Min(_caretPosition, _selectionAnchor);
            int end = Mathf.Max(_caretPosition, _selectionAnchor);
            _text = _text.Remove(start, end - start);
            _caretPosition = _selectionAnchor = start;
            if (!silent) Changed();
        }

        private void Copy()
        {
            if (!HasSelection) return;
            int start = Mathf.Min(_caretPosition, _selectionAnchor);
            int end = Mathf.Max(_caretPosition, _selectionAnchor);
            GUIUtility.systemCopyBuffer = _text.Substring(start, end - start);
        }

        private void Paste()
        {
            if (_readOnly) return;
            string clipboard = GUIUtility.systemCopyBuffer;
            if (string.IsNullOrEmpty(clipboard)) return;
            if (!_multiline) clipboard = clipboard.Replace("\r", string.Empty).Replace("\n", " ");
            Insert(clipboard);
        }

        private string ApplyLimit(string value) =>
            _characterLimit > 0 && value.Length > _characterLimit
                ? value.Substring(0, _characterLimit)
                : value;

        private void Changed()
        {
            _desiredCaretX = float.NaN;
            _visualsDirty = true;
            _onValueChanged.Invoke(_text);
        }

        // ------------------------------------------------------- caret movement

        private void SetCaret(int index, bool extendSelection)
        {
            _caretPosition = Mathf.Clamp(index, 0, _text.Length);
            if (!extendSelection) _selectionAnchor = _caretPosition;
            _desiredCaretX = float.NaN;
            _blinkStart = Time.unscaledTime;
            _visualsDirty = true;
        }

        private void MoveHorizontally(int direction, bool byWord, bool extendSelection)
        {
            // Collapsing a selection with a plain arrow key jumps to its edge.
            if (!extendSelection && HasSelection && !byWord)
            {
                int edge = direction < 0
                    ? Mathf.Min(_caretPosition, _selectionAnchor)
                    : Mathf.Max(_caretPosition, _selectionAnchor);
                SetCaret(edge, false);
                return;
            }

            int next = direction < 0
                ? (byWord ? TextHitTest.PreviousWord(_text, _caretPosition)
                          : TextHitTest.PreviousCaret(_text, _caretPosition))
                : (byWord ? TextHitTest.NextWord(_text, _caretPosition)
                          : TextHitTest.NextCaret(_text, _caretPosition));
            SetCaret(next, extendSelection);
        }

        private void MoveVertically(int direction, bool extendSelection)
        {
            if (_textComponent == null) return;
            var layout = _textComponent.EnsureLayout();
            if (float.IsNaN(_desiredCaretX))
                _desiredCaretX = TextHitTest.GetCaretRect(layout, _caretPosition, 0f).center.x;

            int target = TextHitTest.MoveVertically(layout, _caretPosition, direction, _desiredCaretX);
            float desired = _desiredCaretX;
            SetCaret(target, extendSelection);
            _desiredCaretX = desired; // survives the move, so up/down does not drift
        }

        private int LineEdge(bool toStart)
        {
            if (_textComponent == null) return toStart ? 0 : _text.Length;
            var layout = _textComponent.EnsureLayout();
            if (layout.Lines.Count == 0) return toStart ? 0 : _text.Length;

            var line = layout.Lines[TextHitTest.GetLineForIndex(layout, _caretPosition)];
            return toStart ? line.TextStart : line.TextStart + line.TextLength;
        }

        // ------------------------------------------------------------- visuals

        private void EnsureCaretGraphic()
        {
            if (_caret != null || _textComponent == null) return;

            var go = new GameObject("Caret", typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(_textComponent.transform, false);
            go.hideFlags = HideFlags.DontSave;
            _caret = go.AddComponent<HappyTextCaret>();

            // Sharing the label's rect AND pivot puts the caret in exactly the
            // coordinate frame the label reports its geometry in.
            var rect = _caret.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = _textComponent.rectTransform.pivot;
            rect.sizeDelta = Vector2.zero;
            rect.anchoredPosition = Vector2.zero;
        }

        /// <summary>Pushes text, scroll offset and caret geometry to the children.</summary>
        public void UpdateVisuals()
        {
            _visualsDirty = false;
            if (_textComponent == null) return;

            EnsureCaretGraphic();
            _textComponent.Text = _text;
            if (_placeholder != null)
                _placeholder.enabled = _text.Length == 0;

            ScrollCaretIntoView();
            UpdateCaretGeometry();
        }

        /// <summary>Nudges the text label's scroll offset until the caret is inside the box.</summary>
        private void ScrollCaretIntoView()
        {
            if (!_focused)
            {
                _textComponent.ScrollOffset = Vector2.zero;
                return;
            }

            var box = _textComponent.rectTransform.rect;
            var offset = _textComponent.ScrollOffset;
            for (int pass = 0; pass < 2; pass++)
            {
                var caret = _textComponent.GetCaretRect(_caretPosition, _caretWidth);
                float dx = 0f, dy = 0f;
                if (caret.xMax > box.xMax) dx = caret.xMax - box.xMax;
                else if (caret.xMin < box.xMin) dx = caret.xMin - box.xMin;
                if (caret.yMax > box.yMax) dy = -(caret.yMax - box.yMax);
                else if (caret.yMin < box.yMin) dy = box.yMin - caret.yMin;

                if (Mathf.Approximately(dx, 0f) && Mathf.Approximately(dy, 0f)) break;
                offset += new Vector2(dx, dy);
                _textComponent.ScrollOffset = offset;
            }

            // Never scroll past the start of the text.
            if (_textComponent.ScrollOffset.x < 0f || _textComponent.ScrollOffset.y > 0f)
            {
                _textComponent.ScrollOffset = new Vector2(
                    Mathf.Max(0f, _textComponent.ScrollOffset.x),
                    Mathf.Min(0f, _textComponent.ScrollOffset.y));
            }
        }

        private void UpdateCaretGeometry()
        {
            if (_caret == null || _textComponent == null) return;

            _caret.color = _caretColor;
            if (!_focused)
            {
                _caret.SetGeometry(default, false, null);
                return;
            }

            _selectionRects.Clear();
            if (HasSelection)
                _textComponent.GetSelectionRects(_selectionAnchor, _caretPosition, _selectionRects);

            bool visible = _caretBlinkRate <= 0f ||
                (Time.unscaledTime - _blinkStart) % (1f / _caretBlinkRate) < 0.5f / _caretBlinkRate;
            var caretRect = _textComponent.GetCaretRect(_caretPosition, _caretWidth);
            _caret.SetGeometry(caretRect, visible && !HasSelection, _selectionRects);
        }
    }
}
