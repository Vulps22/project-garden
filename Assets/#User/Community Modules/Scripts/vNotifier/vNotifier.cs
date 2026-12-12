using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine.XR;

namespace Vulps22.Test.GrowAGarden
{
    /// <summary>
    /// Short toasts to the local player with a chime: <c>vNotifier.Push("…")</c>. Local only. See Documentation/vNotifier/README.md.
    /// </summary>
    public class vNotifier : MonoBehaviour
    {
        public const float DEFAULT_SECONDS = 3f;
        private const float MIN_SECONDS = 0.5f;
        private const float FADE_SECONDS = 0.25f;
        private const float QUIET_SECONDS = 5f;
        private const int MAX_SHOWN = 4;

        /// <summary>Whether toasts are shown. Null means always. Off, a push only logs.</summary>
        public static Func<bool> IsEnabled;

        /// <summary>Whether toasts show as a screen HUD instead of a panel fixed to the eyes. Null means when XR is off.</summary>
        public static Func<bool> UseScreenHud;

        [Header("Version: [2026-12-06]")]
        [Tooltip("Plays the chime. In the scene from load, so Somnium routes it through the player's volume settings.")]
        [SerializeField] private AudioSource _audio;
        [Tooltip("The chime. Silent when a push comes less than 5 s after the last one.")]
        [SerializeField] private AudioClip _sound;
        [Tooltip("The toast's font. Empty uses TextMeshPro's default.")]
        [SerializeField] private TMP_FontAsset _font;
        [Tooltip("How far in front of the eyes the toasts sit, in metres.")]
        [SerializeField] private float _distance = 0.6f;
        [Tooltip("How far below the middle of the view the first toast sits, in metres at that distance.")]
        [SerializeField] private float _below = 0.06f;

        private static vNotifier _instance;

        private RectTransform _column;
        private Camera _camera;
        private Material _boxMaterial;
        private float _lastPush = float.NegativeInfinity;
        private readonly List<(CanvasGroup group, float shownAt, float seconds, string text)> _shown = new List<(CanvasGroup, float, float, string)>();
        private bool _onScreen;
        private GameObject _screenRoot;

        /// <summary>Shows a toast to this player for three seconds.</summary>
        public static void Push(string text) => Push(text, DEFAULT_SECONDS);

        /// <summary>Shows a toast to this player for <paramref name="seconds"/>, at least half a second.</summary>
        public static void Push(string text, float seconds)
        {
            if (_instance == null) { Debug.LogWarning($"[vNotifier] Push() — no vNotifier in the scene; dropped '{text}'"); return; }
            _instance.Show(text, Mathf.Max(MIN_SECONDS, seconds));
        }

        /// <summary>Takes down every toast showing this text before its time is up.</summary>
        public static void Withdraw(string text)
        {
            if (_instance == null) return;
            for (int i = _instance._shown.Count - 1; i >= 0; i--)
                if (_instance._shown[i].text == text) _instance.Drop(i);
        }

        private void Awake()
        {
            if (_instance != null && _instance != this) Debug.LogWarning($"[vNotifier] Awake() '{gameObject.name}' — a second vNotifier; this one takes over");
            _instance = this;
            enabled = false;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
            if (_column != null) Destroy(_column.gameObject);
            if (_screenRoot != null) Destroy(_screenRoot);
            if (_boxMaterial != null) Destroy(_boxMaterial);
        }

        private void Show(string text, float seconds)
        {
            if (IsEnabled != null && !IsEnabled()) { Debug.Log($"[vNotifier] Show() '{gameObject.name}' — notifications off; '{text}'"); return; }
            if (!EnsureColumn()) { Debug.LogWarning($"[vNotifier] Show() '{gameObject.name}' — no camera to show '{text}' on"); return; }

            bool chime = Time.time - _lastPush >= QUIET_SECONDS;
            _lastPush = Time.time;
            if (chime && _audio != null && _sound != null) _audio.PlayOneShot(_sound);
            Debug.Log($"[vNotifier] Show() '{gameObject.name}' — '{text}'{(chime ? string.Empty : ", silent")}");

            while (_shown.Count >= MAX_SHOWN) Drop(0);
            _shown.Add((MakeToast(text), Time.time, seconds, text));
            enabled = true;
        }

        private void Update()
        {
            for (int i = _shown.Count - 1; i >= 0; i--)
            {
                (CanvasGroup group, float shownAt, float seconds, _) = _shown[i];
                if (group == null) { _shown.RemoveAt(i); continue; }
                float age = Time.time - shownAt;
                if (age >= seconds) { Drop(i); continue; }
                group.alpha = Mathf.Clamp01(Mathf.Min(age, seconds - age) / FADE_SECONDS);
            }
            if (_shown.Count == 0) enabled = false;
        }

        private void Drop(int index)
        {
            if (_shown[index].group != null) Destroy(_shown[index].group.gameObject);
            _shown.RemoveAt(index);
        }

        private static bool ScreenHud() => UseScreenHud != null ? UseScreenHud() : !XRSettings.enabled;

        private bool EnsureColumn()
        {
            if (ScreenHud()) return EnsureScreenColumn();
            if (_onScreen) { if (_screenRoot != null) Destroy(_screenRoot); _screenRoot = null; _column = null; }
            _onScreen = false;
            Camera camera = Camera.main;
            if (camera == null) return false;
            if (_column != null && camera == _camera) return true;
            if (_column != null) Destroy(_column.gameObject);
            _shown.Clear();
            _camera = camera;

            var go = new GameObject("vNotifier", typeof(RectTransform), typeof(Canvas), typeof(VerticalLayoutGroup));
            go.layer = (camera.cullingMask & 1) != 0 ? 0 : LowestLayer(camera.cullingMask);
            _column = (RectTransform)go.transform;
            _column.SetParent(camera.transform, false);
            _column.localPosition = new Vector3(0f, -_below, _distance);
            _column.localRotation = Quaternion.identity;
            _column.localScale = Vector3.one * 0.0002f;
            _column.pivot = new Vector2(0.5f, 1f);
            _column.sizeDelta = new Vector2(900f, 600f);

            Canvas canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 32000;
            Stack(go.GetComponent<VerticalLayoutGroup>());

            if (_boxMaterial == null)
            {
                _boxMaterial = new Material(Canvas.GetDefaultCanvasMaterial());
                OnTop(_boxMaterial);
            }
            return true;
        }

        private bool EnsureScreenColumn()
        {
            if (_onScreen && _column != null) return true;
            if (_column != null) Destroy(_column.gameObject);
            _shown.Clear();
            _onScreen = true;

            var root = new GameObject("vNotifier (2D)", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            _screenRoot = root;
            Canvas canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var go = new GameObject("Column", typeof(RectTransform), typeof(VerticalLayoutGroup));
            _column = (RectTransform)go.transform;
            _column.SetParent(root.transform, false);
            _column.anchorMin = _column.anchorMax = _column.pivot = new Vector2(0.5f, 1f);
            _column.anchoredPosition = new Vector2(0f, -40f);
            _column.sizeDelta = new Vector2(900f, 600f);
            _column.localScale = Vector3.one * 0.6f;
            Stack(go.GetComponent<VerticalLayoutGroup>());

            if (_boxMaterial == null) _boxMaterial = new Material(Canvas.GetDefaultCanvasMaterial());
            return true;
        }

        private static void Stack(VerticalLayoutGroup layout)
        {
            layout.spacing = 12;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
        }

        private CanvasGroup MakeToast(string text)
        {
            var go = new GameObject("Toast", typeof(RectTransform), typeof(Image), typeof(CanvasGroup), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            go.layer = _column.gameObject.layer;
            go.transform.SetParent(_column, false);
            go.transform.SetAsLastSibling();

            Image box = go.GetComponent<Image>();
            box.color = new Color(0.07f, 0.1f, 0.14f, 0.88f);
            box.material = _boxMaterial;
            box.raycastTarget = false;
            go.GetComponent<LayoutElement>().preferredWidth = 900f;
            var padding = go.GetComponent<VerticalLayoutGroup>();
            padding.padding = new RectOffset(32, 32, 20, 20);
            padding.childControlWidth = true;
            padding.childControlHeight = true;
            padding.childForceExpandHeight = false;

            var label = new GameObject("Text", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.gameObject.layer = go.layer;
            label.transform.SetParent(go.transform, false);
            if (_font != null) label.font = _font;
            label.text = text;
            label.fontSize = 48;
            label.color = Color.white;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.raycastTarget = false;
            OnTop(label.fontMaterial);

            CanvasGroup group = go.GetComponent<CanvasGroup>();
            group.alpha = 0f;
            return group;
        }

        private static void OnTop(Material material)
        {
            material.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            material.renderQueue = 4000;
        }

        private static int LowestLayer(int mask)
        {
            for (int i = 0; i < 32; i++) if ((mask & (1 << i)) != 0) return i;
            return 0;
        }
    }
}
