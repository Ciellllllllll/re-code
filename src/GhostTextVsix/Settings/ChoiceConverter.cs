using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;

namespace GhostTextVsix.Settings;

/// <summary>
/// オプション画面で、値の代わりに日本語の名前を見せて一覧から選ばせる。
/// </summary>
internal abstract class ChoiceConverter<T> : TypeConverter
{
    private readonly IReadOnlyDictionary<T, string> _names;
    private readonly TypeConverter _inner = TypeDescriptor.GetConverter(typeof(T));

    protected ChoiceConverter(IReadOnlyDictionary<T, string> names)
    {
        _names = names;
    }

    public override bool GetStandardValuesSupported(ITypeDescriptorContext context)
    {
        return true;
    }

    public override bool GetStandardValuesExclusive(ITypeDescriptorContext context)
    {
        return true;
    }

    public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context)
    {
        return new StandardValuesCollection((ICollection)_names.Keys.ToList());
    }

    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType)
    {
        return sourceType == typeof(string);
    }

    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        foreach (var pair in _names)
        {
            if (pair.Value.Equals(value))
            {
                return pair.Key;
            }
        }

        return _inner.ConvertFrom(context, culture, value);
    }

    public override object ConvertTo(
        ITypeDescriptorContext context,
        CultureInfo culture,
        object value,
        Type destinationType)
    {
        // 設定の保存時は InvariantCulture で呼ばれる。表示名を変えても読めるよう、元の値で保存する。
        if (destinationType == typeof(string)
            && !CultureInfo.InvariantCulture.Equals(culture)
            && value is T choice
            && _names.TryGetValue(choice, out var name))
        {
            return name;
        }

        return _inner.ConvertTo(context, culture, value, destinationType);
    }
}

internal sealed class OnOffConverter : ChoiceConverter<bool>
{
    public OnOffConverter()
        : base(new Dictionary<bool, string> { [true] = "オン", [false] = "オフ" })
    {
    }
}

internal sealed class ModelChoiceConverter : ChoiceConverter<ModelChoice>
{
    public ModelChoiceConverter()
        : base(new Dictionary<ModelChoice, string>
        {
            [ModelChoice.Qwen05B] = "Qwen2.5-Coder 0.5B（0.9 GB）",
            [ModelChoice.Qwen15B] = "Qwen2.5-Coder 1.5B（2.3 GB、おすすめ）",
            [ModelChoice.Qwen3B] = "Qwen2.5-Coder 3B（3.9 GB、研究・評価用）",
            [ModelChoice.Qwen7B] = "Qwen2.5-Coder 7B（5.2 GB）",
            [ModelChoice.Mellum4B] = "Mellum 4B（6.2 GB）",
            [ModelChoice.StarCoder3B] = "StarCoder2 3B（3.8 GB）",
            [ModelChoice.StarCoder7B] = "StarCoder2 7B（5.2 GB）",
            [ModelChoice.CodeGemma2B] = "CodeGemma 2B（3.0 GB）"
        })
    {
    }
}
