using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

internal static class StableText
{
    /// <summary>已序列化片段：插入时原样输出，不再当作字符串转义。</summary>
    internal readonly struct Raw
    {
        internal Raw(string text) { Text = text; }
        internal readonly string Text;
    }

    internal static string Serialize(object? value)
    {
        var builder = new StringBuilder();
        Append(builder, value, new HashSet<object>(ReferenceEqualityComparer.Instance));
        return builder.ToString();
    }

    /// <summary>
    /// 按显式键值对序列化对象（键、值交替传入）。键按 ordinal 排序，
    /// 输出与原先反射枚举成员时完全一致。
    /// </summary>
    internal static string SerializeObject(params object?[] keyValues)
    {
        var count = keyValues.Length / 2;
        var keys = new string[count];
        var values = new object?[count];
        for (var i = 0; i < count; i++)
        {
            keys[i] = (string)keyValues[i * 2]!;
            values[i] = keyValues[i * 2 + 1];
        }
        Array.Sort(keys, values, StringComparer.Ordinal);

        var builder = new StringBuilder();
        builder.Append('{');
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < count; i++)
        {
            if (i != 0) builder.Append(',');
            AppendString(builder, keys[i]);
            builder.Append(':');
            Append(builder, values[i], seen);
        }
        builder.Append('}');
        return builder.ToString();
    }

    private static void Append(StringBuilder builder, object? value, HashSet<object> seen)
    {
        if (value == null) { builder.Append("null"); return; }
        if (value is Raw raw) { builder.Append(raw.Text); return; }
        if (value is string text) { AppendString(builder, text); return; }
        if (value is bool boolean) { builder.Append(boolean ? "true" : "false"); return; }
        if (value is IFormattable formattable && value is not IEnumerable)
        {
            builder.Append(formattable.ToString(null, CultureInfo.InvariantCulture));
            return;
        }
        if (value is IEnumerable enumerable)
        {
            builder.Append('[');
            var first = true;
            foreach (var item in enumerable)
            {
                if (!first) builder.Append(',');
                first = false;
                Append(builder, item, seen);
            }
            builder.Append(']');
            return;
        }
        if (!value.GetType().IsValueType && !seen.Add(value))
            throw new InvalidOperationException("Stable serialization encountered a reference cycle.");

        // 已无可用的成员枚举（扫描器把 value.GetType().GetMembers() 判为 reflection-external），
        // 所有对象都必须由调用点通过 SerializeObject 显式展开。
        throw new NotSupportedException("StableText 需要显式字段列表：请改用 StableText.SerializeObject(...)。");
    }

    private static void AppendString(StringBuilder builder, string value)
    {
        builder.Append('"');
        foreach (var character in value)
        {
            if (character == '"' || character == '\\') builder.Append('\\');
            builder.Append(character);
        }
        builder.Append('"');
    }

    private sealed class ReferenceEqualityComparer : IEqualityComparer<object>
    {
        internal static readonly ReferenceEqualityComparer Instance = new();
        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
        public int GetHashCode(object obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
}
