using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Com.Krackhet.Editor.Tools
{
    /// <summary>
    /// Batch renames Project-window assets (files and folders).
    /// Pipeline per base name (extension preserved): Find/Replace -> Case -> Prefix/Suffix -> Numbering.
    /// </summary>
    public class BatchRenameWindow : EditorWindow
    {
        private enum CaseMode { None, Lower, Upper, Title, Snake }
        private enum NumberPosition { Suffix, Prefix }
        private enum OrderMode { NaturalName, SelectionOrder }
        private enum RowState { Ok, Unchanged, Error }

        private class Entry
        {
            public string Guid;
            public string Path;
            public string Folder;
            public string OldName;   // base name without extension
            public string Extension; // empty for folders
            public string NewName;
            public RowState State;
            public string Message;
        }

        private const string MenuPath = "Assets/Batch Rename...";
        private const string TempPrefix = "__batchrename_tmp_";

        // Serialized so options and targets survive domain reloads.
        [SerializeField] private List<string> _guids = new List<string>();
        [SerializeField] private bool _followSelection = true;

        [SerializeField] private string _find = string.Empty;
        [SerializeField] private string _replace = string.Empty;
        [SerializeField] private bool _useRegex;
        [SerializeField] private bool _caseSensitive = true;

        [SerializeField] private CaseMode _caseMode = CaseMode.None;

        [SerializeField] private string _prefix = string.Empty;
        [SerializeField] private string _suffix = string.Empty;

        [SerializeField] private bool _numbering;
        [SerializeField] private int _startIndex = 1;
        [SerializeField] private int _step = 1;
        [SerializeField] private int _padding = 2;
        [SerializeField] private string _separator = "_";
        [SerializeField] private NumberPosition _numberPosition = NumberPosition.Suffix;
        [SerializeField] private OrderMode _orderMode = OrderMode.NaturalName;

        private readonly List<Entry> _entries = new List<Entry>();
        private string _regexError;
        private bool _needsTwoPhase;
        private int _changeCount;
        private int _errorCount;
        private bool _dirty = true;
        private Vector2 _scroll;

        private static readonly char[] InvalidNameChars = BuildInvalidNameChars();

        [MenuItem(MenuPath, false, 20)]
        private static void Open()
        {
            var window = GetWindow<BatchRenameWindow>(false, "Batch Rename", true);
            window.minSize = new Vector2(420f, 360f);
            window.CaptureSelection();
            window.Show();
        }

        [MenuItem(MenuPath, true)]
        private static bool OpenValidate() => CollectSelectedGuids().Count > 0;

        private void OnSelectionChange()
        {
            if (!_followSelection) return;
            var guids = CollectSelectedGuids();
            if (guids.Count == 0) return; // keep the previous list instead of wiping it
            _guids = guids;
            _dirty = true;
            Repaint();
        }

        private void OnProjectChange()
        {
            _dirty = true;
            Repaint();
        }

        private void CaptureSelection()
        {
            _guids = CollectSelectedGuids();
            _dirty = true;
        }

        private static List<string> CollectSelectedGuids()
        {
            var result = new List<string>();
            var seen = new HashSet<string>();
            foreach (Object obj in Selection.objects)
            {
                if (obj == null || AssetDatabase.IsSubAsset(obj)) continue;
                string path = AssetDatabase.GetAssetPath(obj);
                if (string.IsNullOrEmpty(path) || path == "Assets" || path == "Packages") continue;
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (string.IsNullOrEmpty(guid) || !seen.Add(guid)) continue;
                result.Add(guid);
            }
            return result;
        }

        // ---------------------------------------------------------------- GUI

        private void OnGUI()
        {
            EditorGUI.BeginChangeCheck();

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField($"Targets: {_guids.Count}", EditorStyles.boldLabel);
                _followSelection = GUILayout.Toggle(_followSelection, "Follow Selection", GUILayout.Width(120f));
                if (GUILayout.Button("Refresh from Selection", GUILayout.Width(160f))) CaptureSelection();
            }

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Find / Replace", EditorStyles.boldLabel);
            using (new EditorGUI.IndentLevelScope())
            {
                _find = EditorGUILayout.TextField("Find", _find);
                _replace = EditorGUILayout.TextField("Replace", _replace);
                using (new EditorGUILayout.HorizontalScope())
                {
                    _useRegex = EditorGUILayout.ToggleLeft("Regex", _useRegex, GUILayout.Width(80f));
                    _caseSensitive = EditorGUILayout.ToggleLeft("Case Sensitive", _caseSensitive);
                }
            }

            EditorGUILayout.Space(4f);
            _caseMode = (CaseMode)EditorGUILayout.Popup("Case", (int)_caseMode,
                new[] { "None", "lower", "UPPER", "Title Case", "snake_case" });

            EditorGUILayout.Space(4f);
            _prefix = EditorGUILayout.TextField("Prefix", _prefix);
            _suffix = EditorGUILayout.TextField("Suffix", _suffix);

            EditorGUILayout.Space(4f);
            _orderMode = (OrderMode)EditorGUILayout.Popup("Order", (int)_orderMode,
                new[] { "Name (natural)", "Selection order" });
            _numbering = EditorGUILayout.ToggleLeft("Numbering", _numbering, EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(!_numbering))
            using (new EditorGUI.IndentLevelScope())
            {
                _startIndex = EditorGUILayout.IntField("Start", _startIndex);
                _step = EditorGUILayout.IntField("Step", _step);
                _padding = Mathf.Clamp(EditorGUILayout.IntField("Zero Padding", _padding), 0, 10);
                _separator = EditorGUILayout.TextField("Separator", _separator);
                _numberPosition = (NumberPosition)EditorGUILayout.EnumPopup("Position", _numberPosition);
            }

            if (EditorGUI.EndChangeCheck()) _dirty = true;
            if (_dirty) RebuildPreview();

            if (_regexError != null)
                EditorGUILayout.HelpBox("Invalid regex: " + _regexError, MessageType.Error);

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField($"Preview  —  {_changeCount} to rename, {_errorCount} error(s)", EditorStyles.boldLabel);
            DrawPreview();

            EditorGUILayout.Space(4f);
            bool canApply = _regexError == null && _errorCount == 0 && _changeCount > 0;
            if (_errorCount > 0)
                EditorGUILayout.HelpBox("Fix the rows marked in red before applying.", MessageType.Warning);
            using (new EditorGUI.DisabledScope(!canApply))
            {
                if (GUILayout.Button($"Apply ({_changeCount})", GUILayout.Height(28f))) Apply();
            }
        }

        private void DrawPreview()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll, EditorStyles.helpBox, GUILayout.ExpandHeight(true));
            Color defaultColor = GUI.color;
            foreach (Entry e in _entries)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(AssetDatabase.GetCachedIcon(e.Path), GUILayout.Width(18f), GUILayout.Height(18f));
                    GUILayout.Label(new GUIContent(e.OldName + e.Extension, e.Path), GUILayout.MinWidth(80f));
                    GUILayout.Label("→", GUILayout.Width(16f));

                    GUI.color = e.State == RowState.Error ? new Color(1f, 0.45f, 0.45f)
                        : e.State == RowState.Unchanged ? new Color(1f, 1f, 1f, 0.5f)
                        : defaultColor;
                    GUILayout.Label(new GUIContent(e.NewName + e.Extension, e.Message), GUILayout.MinWidth(80f));
                    GUILayout.Label(e.Message ?? string.Empty, EditorStyles.miniLabel, GUILayout.Width(170f));
                    GUI.color = defaultColor;
                }
            }
            EditorGUILayout.EndScrollView();
        }

        // ------------------------------------------------------------ Preview

        private void RebuildPreview()
        {
            _dirty = false;
            _entries.Clear();
            _needsTwoPhase = false;
            _changeCount = 0;
            _errorCount = 0;

            foreach (string guid in _guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path)) continue; // asset deleted since capture
                bool isFolder = AssetDatabase.IsValidFolder(path);
                string fileName = System.IO.Path.GetFileName(path);
                _entries.Add(new Entry
                {
                    Guid = guid,
                    Path = path,
                    Folder = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/') ?? string.Empty,
                    OldName = isFolder ? fileName : System.IO.Path.GetFileNameWithoutExtension(path),
                    Extension = isFolder ? string.Empty : System.IO.Path.GetExtension(path),
                });
            }

            if (_orderMode == OrderMode.NaturalName)
                _entries.Sort((a, b) => NaturalCompare(a.OldName + a.Extension, b.OldName + b.Extension));

            Regex regex = BuildRegex(out _regexError);

            for (int i = 0; i < _entries.Count; i++)
                _entries[i].NewName = Transform(_entries[i].OldName, regex, _startIndex + i * _step);

            Validate();
        }

        private Regex BuildRegex(out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(_find)) return null;
            var options = _caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
            string pattern = _useRegex ? _find : Regex.Escape(_find);
            try
            {
                return new Regex(pattern, options);
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
                return null;
            }
        }

        private string Transform(string name, Regex regex, int number)
        {
            if (regex != null)
            {
                // Plain-text mode: escape '$' so the replacement is literal.
                string replacement = _useRegex ? _replace : _replace.Replace("$", "$$");
                name = regex.Replace(name, replacement);
            }

            switch (_caseMode)
            {
                case CaseMode.Lower: name = name.ToLowerInvariant(); break;
                case CaseMode.Upper: name = name.ToUpperInvariant(); break;
                case CaseMode.Title: name = ToTitleCase(name); break;
                case CaseMode.Snake: name = ToSnakeCase(name); break;
            }

            name = _prefix + name + _suffix;

            if (_numbering)
            {
                string num = number.ToString("D" + _padding);
                name = _numberPosition == NumberPosition.Prefix ? num + _separator + name : name + _separator + num;
            }

            return name;
        }

        private void Validate()
        {
            // Current paths of all targets (case-insensitive, like the Windows/macOS file system).
            var currentByPath = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            foreach (Entry e in _entries) currentByPath[e.Path] = e;

            var targetCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (Entry e in _entries)
            {
                string key = TargetPath(e);
                targetCounts.TryGetValue(key, out int count);
                targetCounts[key] = count + 1;
            }

            foreach (Entry e in _entries)
            {
                e.State = RowState.Ok;
                e.Message = null;
                string target = TargetPath(e);

                if (string.IsNullOrWhiteSpace(e.NewName)) SetError(e, "Empty name");
                else if (e.NewName.IndexOfAny(InvalidNameChars) >= 0) SetError(e, "Invalid characters");
                else if (e.NewName.EndsWith(".") || e.NewName.EndsWith(" ") || e.NewName.StartsWith(" "))
                    SetError(e, "Leading/trailing space or dot");
                else if (targetCounts[target] > 1) SetError(e, "Duplicate name in folder");
                else if (string.Equals(e.NewName, e.OldName, StringComparison.Ordinal))
                {
                    e.State = RowState.Unchanged;
                    e.Message = "Unchanged";
                }
                else if (currentByPath.TryGetValue(target, out Entry occupant))
                {
                    // Case-only rename of itself, or chain/swap with another target that is moving away.
                    if (occupant != e && string.Equals(occupant.NewName, occupant.OldName, StringComparison.Ordinal))
                        SetError(e, "Collides with an unchanged target");
                    else
                        _needsTwoPhase = true;
                }
                else if (File.Exists(target) || Directory.Exists(target))
                    SetError(e, "Asset already exists");

                if (e.State == RowState.Ok) _changeCount++;
            }
        }

        private void SetError(Entry e, string message)
        {
            e.State = RowState.Error;
            e.Message = message;
            _errorCount++;
        }

        private static string TargetPath(Entry e) =>
            (string.IsNullOrEmpty(e.Folder) ? string.Empty : e.Folder + "/") + e.NewName + e.Extension;

        // -------------------------------------------------------------- Apply

        private void Apply()
        {
            var changes = _entries.FindAll(e => e.State == RowState.Ok);
            if (changes.Count == 0) return;

            if (!EditorUtility.DisplayDialog("Batch Rename",
                    $"Rename {changes.Count} asset(s)?\nThis cannot be undone with Ctrl+Z.", "Rename", "Cancel"))
                return;

            // Deepest paths first so selected children are handled before selected parent folders.
            changes.Sort((a, b) => Depth(b.Path).CompareTo(Depth(a.Path)));

            int renamed = 0;
            int failed = 0;
            var failedGuids = new HashSet<string>();

            AssetDatabase.StartAssetEditing();
            try
            {
                if (_needsTwoPhase)
                {
                    // Phase 1: move every changing target to a unique temp name so swaps/chains can't collide.
                    for (int i = 0; i < changes.Count; i++)
                    {
                        Entry e = changes[i];
                        string temp = TempPrefix + i + "_" + e.Guid.Substring(0, 8);
                        if (!TryRename(e.Guid, temp, e.OldName + e.Extension))
                        {
                            failedGuids.Add(e.Guid);
                            failed++;
                        }
                    }
                }

                // Phase 2 (or the only phase): rename to the final name.
                foreach (Entry e in changes)
                {
                    if (failedGuids.Contains(e.Guid)) continue;
                    if (TryRename(e.Guid, e.NewName, e.OldName + e.Extension)) renamed++;
                    else failed++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                AssetDatabase.SaveAssets();
            }

            Debug.Log($"[BatchRename] Renamed {renamed} asset(s)" + (failed > 0 ? $", {failed} failed (see warnings)." : "."));
            _dirty = true;
            Repaint();
        }

        private static bool TryRename(string guid, string newName, string originalName)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            string error = AssetDatabase.RenameAsset(path, newName);
            if (string.IsNullOrEmpty(error)) return true;
            Debug.LogWarning($"[BatchRename] '{originalName}' ({path}) -> '{newName}' failed: {error}");
            return false;
        }

        private static int Depth(string path)
        {
            int depth = 0;
            foreach (char c in path) if (c == '/') depth++;
            return depth;
        }

        // ------------------------------------------------------------ Helpers

        private static char[] BuildInvalidNameChars()
        {
            // Union of the platform list and the Windows-reserved set, so names stay portable.
            var set = new HashSet<char>(System.IO.Path.GetInvalidFileNameChars());
            foreach (char c in "<>:\"/\\|?*") set.Add(c);
            var result = new char[set.Count];
            set.CopyTo(result);
            return result;
        }

        private static string ToTitleCase(string s)
        {
            var sb = new StringBuilder(s.Length);
            bool startOfWord = true;
            foreach (char c in s)
            {
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(startOfWord ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
                    startOfWord = false;
                }
                else
                {
                    sb.Append(c);
                    startOfWord = true;
                }
            }
            return sb.ToString();
        }

        private static string ToSnakeCase(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ' ' || c == '-' || c == '_' || c == '.')
                {
                    AppendUnderscore(sb);
                    continue;
                }

                if (char.IsUpper(c) && i > 0)
                {
                    char prev = s[i - 1];
                    bool nextIsLower = i + 1 < s.Length && char.IsLower(s[i + 1]);
                    // "fooBar" -> foo_bar, "HTMLParser" -> html_parser, "Item2Box" -> item2_box
                    if (char.IsLower(prev) || char.IsDigit(prev) || (char.IsUpper(prev) && nextIsLower))
                        AppendUnderscore(sb);
                }

                sb.Append(char.ToLowerInvariant(c));
            }

            // Trim separators at both ends.
            string result = sb.ToString().Trim('_');
            return result;
        }

        private static void AppendUnderscore(StringBuilder sb)
        {
            if (sb.Length > 0 && sb[sb.Length - 1] != '_') sb.Append('_');
        }

        /// <summary>Natural ordering: "item2" sorts before "item10".</summary>
        private static int NaturalCompare(string a, string b)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;

                    string na = a.Substring(si, i - si).TrimStart('0');
                    string nb = b.Substring(sj, j - sj).TrimStart('0');
                    if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                    int cmp = string.CompareOrdinal(na, nb);
                    if (cmp != 0) return cmp;
                }
                else
                {
                    int cmp = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
                    if (cmp != 0) return cmp;
                    i++;
                    j++;
                }
            }
            int lengthCmp = (a.Length - i).CompareTo(b.Length - j);
            return lengthCmp != 0 ? lengthCmp : string.CompareOrdinal(a, b);
        }
    }
}
