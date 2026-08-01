using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace HappyText.UGUI
{
    /// <summary>
    /// Draws the caret bar and selection highlight for
    /// <see cref="HappyTextInputField"/>. It is a plain untextured graphic that
    /// shares the text label's rect, so the rectangles it receives are already
    /// in the right space.
    /// </summary>
    [AddComponentMenu("")] // created by the input field, not added by hand
    public sealed class HappyTextCaret : MaskableGraphic
    {
        [SerializeField] private Color _selectionColor = new Color(0.24f, 0.50f, 0.87f, 0.55f);

        private readonly List<Rect> _selection = new List<Rect>();
        private Rect _caret;
        private bool _caretVisible;

        public Color SelectionColor
        {
            get => _selectionColor;
            set { _selectionColor = value; SetVerticesDirty(); }
        }

        protected override void Awake()
        {
            base.Awake();
            raycastTarget = false;
        }

        /// <summary>Replaces the drawn geometry; all rects are in local space.</summary>
        public void SetGeometry(Rect caret, bool caretVisible, List<Rect> selection)
        {
            _caret = caret;
            _caretVisible = caretVisible;
            _selection.Clear();
            if (selection != null) _selection.AddRange(selection);
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            foreach (var rect in _selection)
                AddQuad(vh, rect, _selectionColor);
            if (_caretVisible && _caret.height > 0f)
                AddQuad(vh, _caret, color);
        }

        private static void AddQuad(VertexHelper vh, Rect rect, Color32 tint)
        {
            int start = vh.currentVertCount;
            vh.AddVert(new Vector3(rect.xMin, rect.yMin), tint, Vector2.zero);
            vh.AddVert(new Vector3(rect.xMin, rect.yMax), tint, Vector2.zero);
            vh.AddVert(new Vector3(rect.xMax, rect.yMax), tint, Vector2.zero);
            vh.AddVert(new Vector3(rect.xMax, rect.yMin), tint, Vector2.zero);
            vh.AddTriangle(start, start + 1, start + 2);
            vh.AddTriangle(start, start + 2, start + 3);
        }
    }
}
