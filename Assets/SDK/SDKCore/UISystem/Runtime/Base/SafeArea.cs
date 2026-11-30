using UnityEngine;

namespace LSDK.UISystem
{
    /// <summary>
    /// Kéo RectTransform này vào vùng an toàn của màn hình, tránh tai thỏ, thanh trạng thái và thanh home.
    /// Đặt lên con full-stretch của Canvas, rồi để UI nằm dưới con đó.
    /// Parent phải phủ kín Canvas. Component này tự điều khiển anchor và offset của chính nó.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    [ExecuteAlways]
    public class SafeArea : MonoBehaviour
    {
        [System.Flags]
        public enum Edge
        {
            None = 0,
            Left = 1 << 0,
            Right = 1 << 1,
            Bottom = 1 << 2,
            Top = 1 << 3,
            All = Left | Right | Bottom | Top
        }

        // Sub-pixel canvas jitter must not rebuild layout every frame.
        const float PixelChangeThreshold = 0.5f;

        [SerializeField] bool _conformLeft = true;
        [SerializeField] bool _conformRight = true;
        [SerializeField] bool _conformTop = true;
        [SerializeField] bool _conformBottom = true;

#if UNITY_EDITOR
        [Header("Editor")]
        [SerializeField] bool _simulateInEditor;
        [SerializeField, Min(0f)] float _simulatedLeft;
        [SerializeField, Min(0f)] float _simulatedBottom = 102f;
        [SerializeField, Min(0f)] float _simulatedRight;
        [SerializeField, Min(0f)] float _simulatedTop = 177f;
#endif

        DrivenRectTransformTracker _tracker;
        RectTransform _rect;
        Canvas _canvas;
        Rect _appliedCanvasRect;
        Rect _appliedSafeArea;
        bool _hasApplied;
        bool _forceApply;
        bool _missingCanvasLogged;

        void Awake()
        {
            _rect = (RectTransform)transform;
            CacheCanvas();
        }

        void OnEnable()
        {
            _rect = (RectTransform)transform;
            _tracker.Add(
                this,
                _rect,
                DrivenTransformProperties.Anchors |
                DrivenTransformProperties.AnchoredPosition |
                DrivenTransformProperties.SizeDelta);
            _hasApplied = false;
            Refresh();
        }

        void OnDisable()
        {
            _tracker.Clear();
        }

        void LateUpdate()
        {
#if UNITY_EDITOR
            // Ngoài Play Mode chỉ áp khi đang giả lập, kẻo ghi đè rect trong scene.
            if (!Application.isPlaying && !_simulateInEditor)
                return;
#endif
            Refresh();
        }

#if UNITY_EDITOR
        void OnValidate()
        {
            _forceApply = true;
        }
#endif

        /// <summary>
        /// Maps a safe area in screen pixels onto anchors relative to <paramref name="canvasPixelRect"/>.
        /// Edges omitted from <paramref name="edges"/> stay on the canvas bounds.
        /// Returns false when the canvas or the resulting area has no size.
        /// </summary>
        public static bool TryGetAnchors(
            Rect canvasPixelRect,
            Rect safeArea,
            Edge edges,
            out Vector2 anchorMin,
            out Vector2 anchorMax)
        {
            anchorMin = Vector2.zero;
            anchorMax = Vector2.one;

            if (canvasPixelRect.width <= 0f || canvasPixelRect.height <= 0f)
                return false;

            if (safeArea.width <= 0f || safeArea.height <= 0f)
                return false;

            float xMin = Has(edges, Edge.Left)
                ? Mathf.Clamp(safeArea.xMin, canvasPixelRect.xMin, canvasPixelRect.xMax)
                : canvasPixelRect.xMin;
            float xMax = Has(edges, Edge.Right)
                ? Mathf.Clamp(safeArea.xMax, canvasPixelRect.xMin, canvasPixelRect.xMax)
                : canvasPixelRect.xMax;
            float yMin = Has(edges, Edge.Bottom)
                ? Mathf.Clamp(safeArea.yMin, canvasPixelRect.yMin, canvasPixelRect.yMax)
                : canvasPixelRect.yMin;
            float yMax = Has(edges, Edge.Top)
                ? Mathf.Clamp(safeArea.yMax, canvasPixelRect.yMin, canvasPixelRect.yMax)
                : canvasPixelRect.yMax;

            if (xMax - xMin < 1f || yMax - yMin < 1f)
                return false;

            float width = canvasPixelRect.width;
            float height = canvasPixelRect.height;
            anchorMin = new Vector2((xMin - canvasPixelRect.xMin) / width, (yMin - canvasPixelRect.yMin) / height);
            anchorMax = new Vector2((xMax - canvasPixelRect.xMin) / width, (yMax - canvasPixelRect.yMin) / height);
            return true;
        }

        public void Refresh()
        {
            if (!TryReadBounds(out Rect canvasPixelRect, out Rect safeArea))
                return;

            if (_hasApplied &&
                !_forceApply &&
                !Changed(canvasPixelRect, _appliedCanvasRect) &&
                !Changed(safeArea, _appliedSafeArea))
                return;

            _forceApply = false;
            if (!Apply(canvasPixelRect, safeArea))
                return;

            _appliedCanvasRect = canvasPixelRect;
            _appliedSafeArea = safeArea;
            _hasApplied = true;
        }

        bool Apply(Rect canvasPixelRect, Rect safeArea)
        {
            if (_rect == null)
                _rect = transform as RectTransform;
            if (_rect == null)
                return false;

            if (!TryGetAnchors(canvasPixelRect, safeArea, ConformEdges(), out Vector2 anchorMin, out Vector2 anchorMax))
                return false;

            _rect.anchorMin = anchorMin;
            _rect.anchorMax = anchorMax;
            _rect.offsetMin = Vector2.zero;
            _rect.offsetMax = Vector2.zero;
            return true;
        }

        bool TryReadBounds(out Rect canvasPixelRect, out Rect safeArea)
        {
            canvasPixelRect = default;
            safeArea = default;

            CacheCanvas();
            if (_canvas == null || !_canvas.isActiveAndEnabled)
                return false;

            canvasPixelRect = _canvas.pixelRect;
            if (canvasPixelRect.width <= 0f || canvasPixelRect.height <= 0f)
                return false;

#if UNITY_EDITOR
            if (_simulateInEditor)
            {
                safeArea = Rect.MinMaxRect(
                    canvasPixelRect.xMin + _simulatedLeft,
                    canvasPixelRect.yMin + _simulatedBottom,
                    canvasPixelRect.xMax - _simulatedRight,
                    canvasPixelRect.yMax - _simulatedTop);
                return true;
            }
#endif
            safeArea = Screen.safeArea;
            return true;
        }

        void CacheCanvas()
        {
            if (_canvas != null)
                return;

            var found = GetComponentInParent<Canvas>();
            if (found == null)
            {
                if (_missingCanvasLogged)
                    return;
                _missingCanvasLogged = true;
                Debug.LogError($"SafeArea on '{name}' needs a parent Canvas.", this);
                return;
            }

            _missingCanvasLogged = false;
            _canvas = found.rootCanvas != null ? found.rootCanvas : found;
        }

        Edge ConformEdges()
        {
            Edge edges = Edge.None;
            if (_conformLeft)
                edges |= Edge.Left;
            if (_conformRight)
                edges |= Edge.Right;
            if (_conformBottom)
                edges |= Edge.Bottom;
            if (_conformTop)
                edges |= Edge.Top;
            return edges;
        }

        static bool Changed(Rect current, Rect applied)
        {
            return Mathf.Abs(current.x - applied.x) > PixelChangeThreshold
                || Mathf.Abs(current.y - applied.y) > PixelChangeThreshold
                || Mathf.Abs(current.width - applied.width) > PixelChangeThreshold
                || Mathf.Abs(current.height - applied.height) > PixelChangeThreshold;
        }

        static bool Has(Edge edges, Edge edge)
        {
            return (edges & edge) == edge;
        }
    }
}
