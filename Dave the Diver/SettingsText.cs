using DR.Save;
using System.Globalization;
using System.Resources;
using UnityEngine;
using TextResourceManager = System.Resources.ResourceManager;

namespace DaveQoLPack;

internal sealed class SettingsText
{
    private static readonly TextResourceManager Resources = new("DaveQoLPack.Resources.Settings", typeof(SettingsText).Assembly);
    private static readonly SettingsText English = new(CultureInfo.GetCultureInfo("en"));
    private static readonly SettingsText Chinese = new(CultureInfo.GetCultureInfo("zh-Hans"));
    private readonly Dictionary<string, string> strings = new(StringComparer.Ordinal);

    private SettingsText(CultureInfo culture) => Culture = culture;

    internal CultureInfo Culture { get; }
    internal bool UsesChinese => ReferenceEquals(this, Chinese);

    internal string this[string key]
    {
        get
        {
            if (!strings.TryGetValue(key, out string text))
            {
                text = Resources.GetString(key, Culture) ??
                    throw new MissingManifestResourceException($"Missing settings resource: {key}");
                strings.Add(key, text);
            }
            return text;
        }
    }

    internal static SettingsText For(SystemLanguage language) =>
        language is SystemLanguage.Chinese or SystemLanguage.ChineseSimplified or SystemLanguage.ChineseTraditional
            ? Chinese
            : English;

    internal static SettingsText ForGame()
    {
        if (SaveSystem.hasInstance && SaveSystem.Instance.IsLoadFinished)
        {
            var language = SaveSystem.Instance.UserOptionManager.CurrentSystemLanguage;
            if (language != SystemLanguage.Unknown)
                return For(language);
        }
        return For(Application.systemLanguage);
    }

    internal string FormatNumber(float number, string format, string unitResource) =>
        unitResource is null ? number.ToString(format, Culture) : string.Format(Culture, this[unitResource], number);
}
