#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Assembly = System.Reflection.Assembly;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Dynein.Unity.Authoring
{
    /// <summary>
    /// GetComponent の Type を選ぶ検索付きドロップダウン。
    /// 候補はプロジェクト内の公開コンポーネント型(エディタ専用・非推奨・ジェネリック定義を除く。抽象型は含む)を名前空間ごとにまとめる。
    /// 選んだ型は完全名(FullName)で返す(後から同名の型が増えても解決先が変わらないように)
    /// </summary>
    sealed class ComponentTypeDropdown : AdvancedDropdown
    {
        sealed class TypeItem : AdvancedDropdownItem
        {
            public readonly Type type;
            public TypeItem(string label, Type type) : base(label) { this.type = type; }
        }

        static List<Type>? candidates;
        readonly Action<string> onSelected;

        ComponentTypeDropdown(Action<string> onSelected) : base(new AdvancedDropdownState())
        {
            this.onSelected = onSelected;
            minimumSize = new Vector2(300, 400);
        }

        /// <summary>rect(ボタンの位置)の下に開き、選ばれた型の完全名を onSelected に渡す</summary>
        internal static void Open(Rect rect, Action<string> onSelected) => new ComponentTypeDropdown(onSelected).Show(rect);

        protected override AdvancedDropdownItem BuildRoot()
        {
            var root = new AdvancedDropdownItem(EditorL10n.Tr("Component"));
            var types = Candidates();
            // 検索結果では名前空間が見えないため、短い名前が重複する型だけ名前空間を添える
            var duplicated = new HashSet<string>(types.GroupBy(t => t.Name).Where(g => g.Count() > 1).Select(g => g.Key));
            foreach (var group in types.GroupBy(t => t.Namespace ?? "").OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var folder = new AdvancedDropdownItem(group.Key.Length == 0 ? EditorL10n.Tr("(No namespace)") : group.Key);
                foreach (var type in group.OrderBy(t => t.Name, StringComparer.Ordinal))
                    folder.AddChild(new TypeItem(duplicated.Contains(type.Name) && group.Key.Length != 0 ? $"{type.Name} ({group.Key})" : type.Name, type));
                root.AddChild(folder);
            }
            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item is TypeItem typeItem) onSelected(typeItem.type.FullName!);
        }

        /// <summary>候補の型(ドメインリロードまでキャッシュ)</summary>
        internal static IReadOnlyList<Type> Candidates()
        {
            if (candidates != null) return candidates;
            // スクリプトのアセンブリは、プレイヤーに含まれるものだけ(Editor 用 asmdef を除く)
            var scriptAssemblies = new HashSet<string>(CompilationPipeline.GetAssemblies(AssembliesType.Editor).Select(a => a.name));
            var playerAssemblies = new HashSet<string>(CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies).Select(a => a.name));
            var included = new Dictionary<Assembly, bool>();
            bool IsIncluded(Assembly assembly)
            {
                if (included.TryGetValue(assembly, out var result)) return result;
                var name = assembly.GetName().Name ?? "";
                result = !name.StartsWith("UnityEditor", StringComparison.Ordinal)
                         && (!scriptAssemblies.Contains(name) || playerAssemblies.Contains(name));
                included[assembly] = result;
                return result;
            }
            candidates = TypeCache.GetTypesDerivedFrom<Component>()
                .Where(t => t.IsVisible && !t.ContainsGenericParameters && t.FullName != null
                            && !t.IsDefined(typeof(ObsoleteAttribute), false) && IsIncluded(t.Assembly))
                .ToList();
            return candidates;
        }
    }
}
