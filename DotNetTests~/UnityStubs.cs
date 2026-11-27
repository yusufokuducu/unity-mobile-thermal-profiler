using System;
using System.Collections;
using System.Collections.Generic;

namespace UnityEngine
{
    [Flags]
    public enum HideFlags
    {
        None = 0,
        HideAndDontSave = 61
    }

    [Flags]
    public enum RenderTextureMemoryless
    {
        None = 0,
        Color = 1,
        Depth = 2,
        MSAA = 4
    }

    public class Object
    {
        public string name { get; set; } = string.Empty;
        public HideFlags hideFlags { get; set; }
        public static void DestroyImmediate(Object obj) { }
        public static T FindFirstObjectByType<T>() where T : Object => null;
        public static T FindAnyObjectByType<T>() where T : Object => null;
    }

    public class ScriptableObject : Object
    {
        public static T CreateInstance<T>() where T : ScriptableObject, new() => new T();
    }

    public class Component : Object
    {
        public GameObject gameObject { get; set; }
    }

    public class MonoBehaviour : Component { }

    public sealed class GameObject : Object
    {
        public GameObject() { }
        public GameObject(string name) { this.name = name; }
        public T AddComponent<T>() where T : Component, new() => new T { gameObject = this };
    }

    public class Texture : Object
    {
        public int width { get; set; }
        public int height { get; set; }
    }

    public sealed class Texture2D : Texture
    {
        public Texture2D(int width, int height)
        {
            this.width = width;
            this.height = height;
        }
    }

    public sealed class RenderTexture : Texture
    {
        private bool _created;
        public int antiAliasing { get; set; } = 1;
        public Experimental.Rendering.GraphicsFormat graphicsFormat { get; set; }
        public Experimental.Rendering.GraphicsFormat depthStencilFormat { get; set; }
        public RenderTextureMemoryless memorylessMode { get; set; }
        public bool bindTextureMS { get; set; }
        public bool useMipMap { get; set; }
        public bool autoGenerateMips { get; set; }

        public RenderTexture(int width, int height, int depth, Experimental.Rendering.GraphicsFormat format)
        {
            this.width = width;
            this.height = height;
            graphicsFormat = format;
            if (depth >= 24)
                depthStencilFormat = Experimental.Rendering.GraphicsFormat.D24_UNorm_S8_UInt;
            else if (depth >= 16)
                depthStencilFormat = Experimental.Rendering.GraphicsFormat.D16_UNorm;
        }

        public int ReleaseCallCount { get; private set; }
        public bool Create() { _created = true; return true; }
        public void Release() { _created = false; ReleaseCallCount++; }
        public bool IsCreated() => _created;
    }

    public static class Resources
    {
        public static T[] FindObjectsOfTypeAll<T>() where T : Object => Array.Empty<T>();
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class DisallowMultipleComponent : Attribute { }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class AddComponentMenu : Attribute
    {
        public AddComponentMenu(string menuName) { }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class HeaderAttribute : Attribute
    {
        public HeaderAttribute(string header) { }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeField : Attribute { }

    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
    }

    public struct Rect
    {
        public float x, y, width, height;
        public Rect(float x, float y, float w, float h) { this.x = x; this.y = y; width = w; height = h; }
    }

    public struct Color
    {
        public float r, g, b, a;
        public Color(float r, float g, float b, float a = 1f)
        {
            this.r = r;
            this.g = g;
            this.b = b;
            this.a = a;
        }
        public static Color white => new Color(1f, 1f, 1f, 1f);
        public static Color black => new Color(0f, 0f, 0f, 1f);
    }

    public static class Mathf
    {
        public static int Clamp(int value, int min, int max) => value < min ? min : (value > max ? max : value);
        public static float Clamp(float value, float min, float max) => value < min ? min : (value > max ? max : value);
        public static float Clamp01(float value) => value < 0f ? 0f : (value > 1f ? 1f : value);
        public static int CeilToInt(float f) => (int)Math.Ceiling(f);
        public static int RoundToInt(float f) => (int)Math.Round(f);
        public static float Sqrt(float f) => (float)Math.Sqrt(f);
        public static float Max(float a, float b) => a > b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
    }

    public static class Time
    {
        public static int frameCount { get; set; }
        public static float unscaledDeltaTime { get; set; } = 0.0166f;
        public static float unscaledTime { get; set; }
    }

    public static class Application
    {
        public static bool isPlaying => false;
        public static bool isBatchMode => false;
        public static int targetFrameRate { get; set; } = 60;
    }

    public static class Screen
    {
        public static int width => 2400;
        public static int height => 1080;
    }

    public static class QualitySettings
    {
        public static int antiAliasing { get; set; } = 4;
    }

    public static class Debug
    {
        public static void Log(object message) { }
        public static void LogWarning(object message) { }
        public static void LogError(object message) { }
    }

    public struct FrameTiming
    {
        public double cpuMainThreadFrameTime;
        public double cpuRenderThreadFrameTime;
        public double gpuFrameTime;
    }

    public static class FrameTimingManager
    {
        public static void CaptureFrameTimings() { }
        public static uint GetLatestTimings(uint numFrames, FrameTiming[] timings) => 0;
    }

    public sealed class GUIContent
    {
        public static readonly GUIContent none = new GUIContent();
    }

    public sealed class GUIStyleState
    {
        public Color textColor { get; set; }
    }

    public sealed class GUIStyle
    {
        public bool richText { get; set; }
        public int fontSize { get; set; }
        public GUIStyleState normal { get; } = new GUIStyleState();
        public GUIStyle() { }
        public GUIStyle(GUIStyle other) { }
    }

    public sealed class GUISkin
    {
        public GUIStyle box { get; set; } = new GUIStyle();
        public GUIStyle label { get; set; } = new GUIStyle();
    }

    public static class GUI
    {
        public static GUISkin skin { get; } = new GUISkin();
        public static void Box(Rect position, GUIContent content, GUIStyle style) { }
    }

    public sealed class GUILayoutOption { }

    public static class GUILayout
    {
        public static void BeginArea(Rect screenRect) { }
        public static void EndArea() { }
        public static void Label(string text, GUIStyle style) { }
        public static bool Button(string text, params GUILayoutOption[] options) => false;
        public static GUILayoutOption Height(float h) => new GUILayoutOption();
    }
}

namespace UnityEngine.SceneManagement
{
    public struct Scene
    {
        public string name { get; set; }
    }

    public static class SceneManager
    {
        public static event Action<Scene, Scene> activeSceneChanged;
        public static void RaiseActiveSceneChangedForTest(Scene prev, Scene next) => activeSceneChanged?.Invoke(prev, next);
    }
}

namespace UnityEngine.Profiling
{
    public static class Profiler
    {
        public static long GetTotalAllocatedMemoryLong() => 0;
        public static long GetMonoUsedSizeLong() => 0;
    }
}

namespace UnityEngine.Experimental.Rendering
{
    public enum GraphicsFormat
    {
        None = 0,
        R8_SRGB = 1,
        R8_UNorm = 5,
        R8G8_UNorm = 6,
        R8G8B8A8_SRGB = 4,
        R8G8B8A8_UNorm = 8,
        B8G8R8A8_SRGB = 36,
        B8G8R8A8_UNorm = 37,
        R16_SFloat = 45,
        R16G16_SFloat = 46,
        R16G16B16A16_UNorm = 20,
        R16G16B16A16_SFloat = 48,
        R32_SFloat = 49,
        R32G32_SFloat = 50,
        R32G32B32A32_SFloat = 52,
        B10G11R11_UFloatPack32 = 59,
        A2B10G10R10_UNormPack32 = 54,
        D16_UNorm = 90,
        D24_UNorm = 91,
        D24_UNorm_S8_UInt = 92,
        D32_SFloat = 93,
        D32_SFloat_S8_UInt = 94
    }
}

namespace UnityEngine.Rendering
{
    public abstract class RenderPipeline
    {
        protected virtual void Render(object context, UnityEngine.Object[] cameras) { }
    }

    public abstract class RenderPipelineAsset : ScriptableObject
    {
        protected abstract RenderPipeline CreatePipeline();
    }

    public static class GraphicsSettings
    {
        public static RenderPipelineAsset currentRenderPipeline { get; set; }
    }
}

namespace Unity.Pipeline.Commands
{
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class CliCommandAttribute : Attribute
    {
        public bool MainThreadRequired { get; set; } = true;
        public string[] Tags { get; set; }
        public CliCommandAttribute(string name, string description) { }
    }

    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class CliArgAttribute : Attribute
    {
        public bool Required { get; set; }
        public CliArgAttribute(string name, string description = "") { }
    }
}

namespace UnityEditor
{
    public enum MessageType { None, Info, Warning, Error }

    public enum TextureImporterFormat
    {
        Automatic = -1,
        RGBA32 = 4,
        ASTC_6x6 = 48,
        ASTC_8x8 = 50
    }

    public sealed class TextureImporterPlatformSettings
    {
        public bool overridden { get; set; }
        public TextureImporterFormat format { get; set; } = TextureImporterFormat.Automatic;
    }

    public class AssetImporter : UnityEngine.Object
    {
        public static AssetImporter GetAtPath(string path) => null;
    }

    public sealed class TextureImporter : AssetImporter
    {
        public bool mipmapEnabled { get; set; } = true;
        public TextureImporterPlatformSettings GetPlatformTextureSettings(string platform) => new TextureImporterPlatformSettings();
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class MenuItem : Attribute
    {
        public MenuItem(string itemName) { }
    }

    public static class EditorApplication
    {
        public static Action update;
        public static Action quitting;
        public static void Exit(int returnValue) { }
    }

    public static class AssemblyReloadEvents
    {
        public static Action beforeAssemblyReload;
    }

    public static class PlayerSettings
    {
        public static bool enableFrameTimingStats { get; set; }
    }

    public class EditorWindow : UnityEngine.ScriptableObject
    {
        public UnityEngine.Vector2 minSize { get; set; }
        public UnityEngine.UIElements.VisualElement rootVisualElement { get; } = new UnityEngine.UIElements.VisualElement();
        public static T GetWindow<T>(string title) where T : EditorWindow, new() => new T();
        public void Show() { }
        public void Repaint() { }
    }

    public static class EditorGUIUtility
    {
        public static bool isProSkin => true;
    }

    public static class EditorStyles
    {
        public static UnityEngine.GUIStyle boldLabel { get; } = new UnityEngine.GUIStyle();
        public static UnityEngine.GUIStyle wordWrappedMiniLabel { get; } = new UnityEngine.GUIStyle();
        public static UnityEngine.GUIStyle helpBox { get; } = new UnityEngine.GUIStyle();
    }

    public static class EditorGUILayout
    {
        public static void Space(float width = 6f) { }
        public static void LabelField(string label, params object[] args) { }
        public static void HelpBox(string message, MessageType type) { }
        public static void BeginHorizontal() { }
        public static void EndHorizontal() { }
        public static void BeginVertical(params object[] args) { }
        public static void EndVertical() { }
        public static UnityEngine.Vector2 BeginScrollView(UnityEngine.Vector2 pos) => pos;
        public static void EndScrollView() { }
        public static float Slider(string label, float value, float left, float right) => value;
        public static int IntField(string label, int value) => value;
        public static Enum EnumPopup(string label, Enum selected) => selected;
        public static bool ToggleLeft(string label, bool value) => value;
    }

    public static class EditorUtility
    {
        private static readonly HashSet<UnityEngine.Object> DirtyObjects = new HashSet<UnityEngine.Object>();
        public static bool DisplayDialog(string title, string message, string ok) => true;
        public static string SaveFilePanel(string title, string directory, string defaultName, string extension) => string.Empty;
        public static void RevealInFinder(string path) { }
        public static void SetDirty(UnityEngine.Object target) { if (target != null) DirtyObjects.Add(target); }
        public static void ClearDirty(UnityEngine.Object target) { if (target != null) DirtyObjects.Remove(target); }
        public static bool IsDirty(UnityEngine.Object target) => target != null && DirtyObjects.Contains(target);
        public static bool IsPersistent(UnityEngine.Object target) => false;
    }

    public static class AssetDatabase
    {
        public static string[] FindAssets(string filter) => Array.Empty<string>();
        public static string[] FindAssets(string filter, string[] searchInFolders) => Array.Empty<string>();
        public static string GUIDToAssetPath(string guid) => string.Empty;
        public static T LoadAssetAtPath<T>(string assetPath) where T : UnityEngine.Object => null;
        public static string GetAssetPath(UnityEngine.Object assetObject) => string.Empty;
    }

    public static class Selection
    {
        public static UnityEngine.GameObject activeGameObject { get; set; }
    }

    public static class Undo
    {
        public static void RegisterCreatedObjectUndo(UnityEngine.Object obj, string name) { }
        public static void RecordObject(UnityEngine.Object obj, string name) { }
    }
}

namespace UnityEngine.UIElements
{
    public enum FlexDirection { Column, ColumnReverse, Row, RowReverse }
    public enum Align { Auto, FlexStart, Center, FlexEnd, Stretch }
    public enum Justify { FlexStart, Center, FlexEnd, SpaceBetween, SpaceAround }
    public enum Wrap { NoWrap, Wrap, WrapReverse }
    public enum WhiteSpace { Normal, NoWrap }
    public enum HelpBoxMessageType { None, Info, Warning, Error }
    public enum CollectionVirtualizationMethod { FixedHeight, DynamicHeight }
    public enum SelectionType { None, Single, Multiple }
    public enum AlternatingRowBackground { None, ContentOnly, All }

    public sealed class StyleSheet : UnityEngine.ScriptableObject { }

    public sealed class VisualElementStyleSheetSet
    {
        public void Add(StyleSheet styleSheet) { }
    }

    public sealed class Painter2D
    {
        public float lineWidth { get; set; }
        public UnityEngine.Color strokeColor { get; set; }
        public UnityEngine.Color fillColor { get; set; }
        public void BeginPath() { }
        public void MoveTo(UnityEngine.Vector2 pos) { }
        public void LineTo(UnityEngine.Vector2 pos) { }
        public void ClosePath() { }
        public void Stroke() { }
        public void Fill() { }
    }

    public sealed class MeshGenerationContext
    {
        public Painter2D painter2D { get; } = new Painter2D();
    }

    public struct Length
    {
        public float value { get; set; }
        public Length(float value) { this.value = value; }
        public static Length Percent(float value) => new Length(value);
        public static implicit operator Length(float v) => new Length(v);
    }

    public struct StyleLength
    {
        public Length value { get; set; }
        public StyleLength(Length v) { value = v; }
        public StyleLength(float v) { value = new Length(v); }
        public static implicit operator StyleLength(float v) => new StyleLength(v);
        public static implicit operator StyleLength(Length v) => new StyleLength(v);
    }

    public struct StyleFloat
    {
        public float value { get; set; }
        public StyleFloat(float v) { value = v; }
        public static implicit operator StyleFloat(float v) => new StyleFloat(v);
    }

    public struct StyleColor
    {
        public UnityEngine.Color value { get; set; }
        public StyleColor(UnityEngine.Color c) { value = c; }
        public static implicit operator StyleColor(UnityEngine.Color c) => new StyleColor(c);
    }

    public struct StyleEnum<T> where T : struct, Enum
    {
        public T value { get; set; }
        public StyleEnum(T v) { value = v; }
        public static implicit operator StyleEnum<T>(T v) => new StyleEnum<T>(v);
    }

    public sealed class IStyle
    {
        public StyleEnum<FlexDirection> flexDirection { get; set; }
        public StyleEnum<Align> alignItems { get; set; }
        public StyleEnum<Justify> justifyContent { get; set; }
        public StyleEnum<Wrap> flexWrap { get; set; }
        public StyleFloat flexGrow { get; set; }
        public StyleFloat flexShrink { get; set; }
        public StyleLength width { get; set; }
        public StyleLength height { get; set; }
        public StyleLength minWidth { get; set; }
        public StyleLength minHeight { get; set; }
        public StyleLength maxHeight { get; set; }
        public StyleLength marginTop { get; set; }
        public StyleLength marginBottom { get; set; }
        public StyleLength marginLeft { get; set; }
        public StyleLength marginRight { get; set; }
        public StyleLength paddingTop { get; set; }
        public StyleLength paddingBottom { get; set; }
        public StyleLength paddingLeft { get; set; }
        public StyleLength paddingRight { get; set; }
        public StyleLength borderTopWidth { get; set; }
        public StyleLength borderBottomWidth { get; set; }
        public StyleLength borderLeftWidth { get; set; }
        public StyleLength borderRightWidth { get; set; }
        public StyleColor backgroundColor { get; set; }
        public StyleColor borderTopColor { get; set; }
        public StyleColor borderBottomColor { get; set; }
        public StyleColor borderLeftColor { get; set; }
        public StyleColor borderRightColor { get; set; }
        public StyleColor color { get; set; }
        public StyleLength fontSize { get; set; }
        public StyleEnum<WhiteSpace> whiteSpace { get; set; }
    }

    public class VisualElement
    {
        private readonly List<VisualElement> _children = new List<VisualElement>();
        private readonly HashSet<string> _classes = new HashSet<string>(StringComparer.Ordinal);
        public string name { get; set; } = string.Empty;
        public string tooltip { get; set; } = string.Empty;
        public UnityEngine.Rect contentRect { get; set; } = new UnityEngine.Rect(0, 0, 320, 64);
        public Action<MeshGenerationContext> generateVisualContent { get; set; }
        public VisualElementStyleSheetSet styleSheets { get; } = new VisualElementStyleSheetSet();
        public IStyle style { get; } = new IStyle();
        public int childCount => _children.Count;
        public IReadOnlyList<VisualElement> Children => _children;
        public void Add(VisualElement child) { if (child != null) _children.Add(child); }
        public void Clear() => _children.Clear();
        public void AddToClassList(string className) { if (!string.IsNullOrEmpty(className)) _classes.Add(className); }
        public bool ClassListContains(string className) => _classes.Contains(className);
        public void MarkDirtyRepaint() { }
    }

    public sealed class Column
    {
        public string name { get; set; }
        public string title { get; set; }
        public Length width { get; set; }
        public Length minWidth { get; set; }
        public bool stretchable { get; set; }
        public Func<VisualElement> makeCell { get; set; }
        public Action<VisualElement, int> bindCell { get; set; }
    }

    public sealed class Columns
    {
        private readonly List<Column> _cols = new List<Column>();
        public int Count => _cols.Count;
        public Column this[int index] => _cols[index];
        public void Add(Column c) { if (c != null) _cols.Add(c); }
    }

    public class MultiColumnListView : VisualElement
    {
        public float fixedItemHeight { get; set; } = 24f;
        public CollectionVirtualizationMethod virtualizationMethod { get; set; }
        public SelectionType selectionType { get; set; }
        public AlternatingRowBackground showAlternatingRowBackgrounds { get; set; }
        public Columns columns { get; } = new Columns();
        public IList itemsSource { get; set; }
        public void Rebuild() { }
    }

    public class Label : VisualElement
    {
        public string text { get; set; }
        public Label() : this(string.Empty) { }
        public Label(string text) { this.text = text ?? string.Empty; }
    }

    public class Button : VisualElement
    {
        private readonly Action _clickEvent;
        public string text { get; set; }
        public Button() : this(null) { }
        public Button(Action clickEvent) { _clickEvent = clickEvent; }
        public void InvokeClick() => _clickEvent?.Invoke();
    }

    public sealed class ChangeEvent<T>
    {
        public T previousValue { get; set; }
        public T newValue { get; set; }
    }

    public delegate void EventCallback<in TEventType>(TEventType evt);

    public class TextField : VisualElement
    {
        private string _value = string.Empty;
        private EventCallback<ChangeEvent<string>> _callback;
        public string label { get; set; }
        public string value
        {
            get => _value;
            set
            {
                string prev = _value;
                _value = value ?? string.Empty;
                _callback?.Invoke(new ChangeEvent<string> { previousValue = prev, newValue = _value });
            }
        }
        public TextField() : this(string.Empty) { }
        public TextField(string label) { this.label = label; }
        public void SetValueWithoutNotify(string newValue) { _value = newValue ?? string.Empty; }
        public void RegisterValueChangedCallback(EventCallback<ChangeEvent<string>> callback) { _callback += callback; }
    }

    public class ScrollView : VisualElement { }

    public class ProgressBar : VisualElement
    {
        public string title { get; set; }
        public float lowValue { get; set; } = 0f;
        public float highValue { get; set; } = 100f;
        public float value { get; set; }
    }

    public class HelpBox : VisualElement
    {
        public string text { get; set; }
        public HelpBoxMessageType messageType { get; set; }
        public HelpBox() { }
        public HelpBox(string text, HelpBoxMessageType messageType)
        {
            this.text = text;
            this.messageType = messageType;
        }
    }
}
