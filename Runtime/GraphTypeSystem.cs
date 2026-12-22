#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Dynein
{
    /// <summary>
    /// <para>
    /// Registry of graph type names, literals and direct conversions shared by compilation, export and
    /// execution. Type names match type strings in the format. Conversions are not chained automatically.
    /// Register additional types and conversions for each Flow Set.
    /// </para>
    /// <para>
    /// グラフで扱う型名・リテラル・型変換の共通レジストリ。型名はフォーマットの type に対応する。型変換は直接登録したものだけが有効で、自動連鎖しない。用途セットの型と変換はここに登録する。
    /// </para>
    /// </summary>
    public sealed class GraphTypeSystem
    {
        /// <summary>Shared type system with the standard numeric, string and bool conversions.</summary>
        public static GraphTypeSystem Default => defaultInstance ??= CreateStandard();

        /// <summary>
        /// Registers a type name for variables and literals. Enums use names as literals; reference values
        /// start null unless supplied by the host.
        /// </summary>
        public void RegisterType<T>(string name) => RegisterType(name, typeof(T));

        public void RegisterType(string name, Type type)
        {
            typeByName[name] = type;
            nameByType[type] = name;
        }

        /// <summary>Resolves a registered name to its type.</summary>
        public bool TryGetType(string name, [NotNullWhen(true)] out Type? type) => typeByName.TryGetValue(name, out type);

        /// <summary>Resolves a registered type to its format name.</summary>
        public bool TryGetName(Type type, [NotNullWhen(true)] out string? name) => nameByType.TryGetValue(type, out name);

        /// <summary>Types registered in this Flow Set, also used for editor selection.</summary>
        public IEnumerable<Type> registeredTypes => nameByType.Keys;

        /// <summary>
        /// <para>
        /// Registers a value type literal for Blackboard defaults and port constants. The JSON object contains
        /// named data members; supported member types are primitive, enum and already registered value-type
        /// literals. Use Make to construct unregistered value types.
        /// </para>
        /// <para>
        /// 値型のリテラルを登録する。登録した型は Blackboard の初期値・ポートの入力欄の値を .flow に書ける (未登録の値型は Make ノード + Set モードの初期化式で作る)。
        /// 形式はデータメンバ(<see cref="GraphMemberAccess.DataMembers"/>)の名前付き JSON オブジェクト(例: {"x":1,"y":2,"z":3})。
        /// メンバの型は bool / int / float / string / enum と、リテラル登録済みの値型(先に登録しておく)に限る
        /// </para>
        /// </summary>
        public void RegisterLiteral<T>() where T : struct
        {
            foreach (var (name, type) in GraphMemberAccess.DataMembers(typeof(T)))
            {
                if (!IsLiteralMemberType(type))
                    throw new ArgumentException($"{typeof(T).Name}.{name} ({type.Name}) cannot be represented as a literal. Supply converters with RegisterLiteral(write, read)");
            }
            literals[typeof(T)] = (WriteMembers, json => ReadMembers(typeof(T), json));
        }

        /// <summary>
        /// <para>
        /// Registers custom serialization and deserialization for a value type literal using JSON-compatible
        /// values.
        /// </para>
        /// <para>
        /// 独自形式の値型リテラルを登録する。write は値 → JSON 値(Dictionary / List / string / long / double / bool)、read はその逆
        /// </para>
        /// </summary>
        public void RegisterLiteral<T>(Func<T, object?> write, Func<object?, T> read) where T : struct
            => literals[typeof(T)] = (value => write((T)value), json => (object)read(json));

        /// <summary>Whether the value type has a registered literal representation.</summary>
        public bool HasLiteral(Type type) => literals.ContainsKey(type);

        /// <summary>Writes a registered value type as a JSON value; returns false if unregistered.</summary>
        public bool TryWriteLiteral(object value, out object? json)
        {
            if (literals.TryGetValue(value.GetType(), out var literal))
            {
                json = literal.write(value);
                return true;
            }
            json = null;
            return false;
        }

        /// <summary>
        /// Reads a registered literal from a JSON value; returns false if unregistered and throws for malformed
        /// data.
        /// </summary>
        public bool TryReadLiteral(object? json, Type type, out object? value)
        {
            if (literals.TryGetValue(type, out var literal))
            {
                value = literal.read(json);
                return true;
            }
            value = null;
            return false;
        }

        bool IsLiteralMemberType(Type type)
            => type == typeof(bool) || type == typeof(int) || type == typeof(float) || type == typeof(string) || type.IsEnum
               || literals.ContainsKey(type);

        object? WriteMembers(object value)
        {
            var json = new Dictionary<string, object?>();
            foreach (var (name, _) in GraphMemberAccess.DataMembers(value.GetType()))
            {
                GraphMemberAccess.TryGet(value, name, out var member);
                json[name] = member switch
                {
                    null => null,
                    int i => (long)i,
                    Enum e => Enum.Format(e.GetType(), e, "G"),
                    bool or float or string => member,
                    _ => TryWriteLiteral(member, out var nested) ? nested
                        : throw new InvalidOperationException($"Cannot represent {value.GetType().Name}.{name} as a literal"),
                };
            }
            return json;
        }

        /// <summary>欠けたメンバはゼロのまま。未知のメンバ名は形式エラー(メンバの改名を黙って捨てない)</summary>
        object ReadMembers(Type type, object? json)
        {
            if (json is not Dictionary<string, object?> dict)
                throw new FormatException($"A literal of type {type.Name} must be an object with named members");
            var value = Activator.CreateInstance(type);
            var members = GraphMemberAccess.DataMembers(type);
            foreach (var pair in dict)
            {
                int index = -1;
                for (int i = 0; i < members.Count; i++)
                {
                    if (members[i].name != pair.Key) continue;
                    index = i;
                    break;
                }
                if (index < 0) throw new FormatException($"{type.Name} has an unknown member \"{pair.Key}\" (reconvert the .flow)");
                GraphMemberAccess.TrySet(value, pair.Key, GraphDefinition.ConvertValue(pair.Value, members[index].type, this));
            }
            return value;
        }

        public void RegisterConversion<TFrom, TTo>(Func<TFrom, TTo> converter)
            => table[(typeof(TFrom), typeof(TTo))] = value => converter((TFrom)value);

        /// <summary>
        /// <para>
        /// Registers a synchronous callback after assignment to a variable declared as T. Identical references
        /// or equal value types are skipped; absent/null values are passed as default(T). The callback defines
        /// resource ownership and other effects.
        /// </para>
        /// <para>
        /// 宣言型 T のグラフ変数への代入を、格納直後に同期通知する。 同じ参照(値型は等しい値)への代入は通知しない。未設定・null は default(T) として渡す。
        /// ハンドラは用途セットで登録し、リソースの開始・停止等の意味はハンドラ側で決める。
        /// </para>
        /// </summary>
        public void RegisterAssignment<T>(Action<GraphContext, string, T?, T?> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            assignments[typeof(T)] = (context, name, previous, current) =>
                handler(context, name, previous == null ? default : (T)previous, current == null ? default : (T)current);
        }

        internal bool TryGetAssignment(Type type, out Action<GraphContext, string, object?, object?> handler)
            => assignments.TryGetValue(type, out handler!);

        readonly Dictionary<Type, Action<GraphContext, string, object?, object?>> assignments = new();

        public bool CanConvert(Type from, Type to)
            => to.IsAssignableFrom(from) || table.ContainsKey((from, to));

        public bool TryConvert(object? value, Type to, out object? converted)
        {
            if (value == null)
            {
                converted = null;
                return false;
            }
            var from = value.GetType();
            if (to.IsAssignableFrom(from))
            {
                converted = value;
                return true;
            }
            if (table.TryGetValue((from, to), out var converter))
            {
                converted = converter(value);
                return true;
            }
            converted = null;
            return false;
        }

        /// <summary>
        /// <para>
        /// Registers a C# invocation handler for Call, CallWith and Spawn. T may be a base class or interface;
        /// resolution uses assignability. Prefer IGraphCallable for types you control.
        /// </para>
        /// <para>
        /// C# オブジェクトを Call / CallWith / Spawn で「呼べる」ようにする (IGraphCallable を実装できない・したくない型向け。自作型は IGraphCallable
        /// 実装が簡単)。 T は基底クラス・インターフェースでもよい(IsAssignableFrom で解決し、結果はキャッシュされる)。
        /// </para>
        /// </summary>
        public void RegisterInvoker<T>(Func<T, GraphContext, CancellationToken, UniTask> invoker)
        {
            invokers[typeof(T)] = (target, context, cancel) => invoker((T)target, context, cancel);
            invokerCache.Clear();
        }

        internal bool TryGetInvoker(Type type, [NotNullWhen(true)] out Func<object, GraphContext, CancellationToken, UniTask>? invoker)
        {
            if (invokerCache.TryGetValue(type, out var cached))
            {
                invoker = cached;
                return cached != null;
            }
            foreach (var pair in invokers)
            {
                if (!pair.Key.IsAssignableFrom(type)) continue;
                invokerCache[type] = pair.Value;
                invoker = pair.Value;
                return true;
            }
            invokerCache[type] = null;
            invoker = null;
            return false;
        }

        public static GraphTypeSystem CreateStandard()
        {
            var s = new GraphTypeSystem();

            // 標準の型名(ランタイムフォーマットの "type")
            s.RegisterType<bool>("bool");
            s.RegisterType<int>("int");
            s.RegisterType<float>("float");
            s.RegisterType<string>("string");

            // オブジェクトモデルの型名(サブグラフインスタンス / グラフ型 / 任意型)。
            // いずれも参照型なので変数は宣言のみ(null 開始)になる
            s.RegisterType<GraphObject>("instance");
            s.RegisterType<GraphOperation>("operation");
            s.RegisterType<GraphDefinition>("graph");
            s.RegisterType<object>("any");

            // int / float / string は相互変換(数値化の失敗は 0)
            s.RegisterConversion<int, float>(v => v);
            s.RegisterConversion<float, int>(v => (int)v);
            s.RegisterConversion<int, string>(v => v.ToString(CultureInfo.InvariantCulture));
            // float → string は小数2桁固定(Vector3.ToString の F2 に揃える)
            s.RegisterConversion<float, string>(v => GraphValue.FormatFloat(v));
            s.RegisterConversion<string, int>(GraphValue.ParseInt);
            s.RegisterConversion<string, float>(GraphValue.ParseFloat);

            // bool は "true"/"false" 文字列とのみ相互変換
            s.RegisterConversion<bool, string>(v => v ? "true" : "false");
            s.RegisterConversion<string, bool>(GraphValue.ParseBool);

            // JSON 解析やホスト側コードから来る long / double も受ける
            s.RegisterConversion<long, int>(v => (int)v);
            s.RegisterConversion<long, float>(v => v);
            s.RegisterConversion<long, string>(v => v.ToString(CultureInfo.InvariantCulture));
            s.RegisterConversion<double, float>(v => (float)v);
            s.RegisterConversion<double, int>(v => (int)v);
            s.RegisterConversion<double, string>(v => v.ToString(CultureInfo.InvariantCulture));

            return s;
        }

        readonly Dictionary<(Type from, Type to), Func<object, object?>> table = new();
        readonly Dictionary<Type, (Func<object, object?> write, Func<object?, object> read)> literals = new();
        readonly Dictionary<string, Type> typeByName = new();
        readonly Dictionary<Type, string> nameByType = new();
        readonly Dictionary<Type, Func<object, GraphContext, CancellationToken, UniTask>> invokers = new();
        readonly Dictionary<Type, Func<object, GraphContext, CancellationToken, UniTask>?> invokerCache = new();
        static GraphTypeSystem? defaultInstance;
    }
}
