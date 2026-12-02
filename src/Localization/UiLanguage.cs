using System;
using System.Collections.Generic;
using System.Linq;

namespace RoomTools.Localization;

internal sealed class UiLanguage
{
    internal const string Auto = "auto";
    internal static readonly UiLanguage English = new("en", "English", "en-US", EnglishText.Strings,
        new[] { "Microsoft YaHei UI", "Segoe UI" });
    internal static readonly UiLanguage Chinese = new("zh", "简体中文", "zh-CN", ChineseText.Strings,
        new[] { "Microsoft YaHei UI", "Segoe UI" },
        new Dictionary<NameKind, IReadOnlyDictionary<string, string>> { [NameKind.Item] = ChineseItemNames.Names });

    internal static readonly UiLanguage[] Options = { Chinese, English };
    internal static readonly string[] PreferenceIds = new[] { Auto }.Concat(Options.Select(option => option.Id)).ToArray();

    internal enum NameKind { Item, Enemy, Map }

    private UiLanguage(string id, string caption, string gameLocale, IReadOnlyDictionary<string, string> strings,
        string[] fontFamilies, IReadOnlyDictionary<NameKind, IReadOnlyDictionary<string, string>>? names = null)
    {
        Id = id;
        Caption = caption;
        GameLocale = gameLocale;
        Strings = strings;
        FontFamilies = fontFamilies;
        Names = names;
    }

    internal string Id { get; }
    internal string Caption { get; }
    internal string GameLocale { get; }
    internal IReadOnlyDictionary<string, string> Strings { get; }
    internal string[] FontFamilies { get; }
    internal IReadOnlyDictionary<NameKind, IReadOnlyDictionary<string, string>>? Names { get; }

    // 原版语言先按完整地区代码匹配，再接受系统提供的两字母语言代码。
    internal static UiLanguage Resolve(string preference, string? gameLocale) => preference == Auto
        ? Options.FirstOrDefault(option => string.Equals(option.GameLocale, gameLocale, StringComparison.OrdinalIgnoreCase))
            ?? Options.FirstOrDefault(option => string.Equals(option.Id, gameLocale, StringComparison.OrdinalIgnoreCase))
            ?? English
        : Options.FirstOrDefault(option => option.Id == preference) ?? English;
}
