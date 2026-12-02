using System;
using System.Globalization;
using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Game;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;

namespace RoomTools.Localization;

internal sealed class UiText
{
    internal UiLanguage Language { get; }
    private static readonly System.Reflection.FieldInfo? LocalizedReference =
        AccessTools.Field(typeof(LocalizedAsset), "stringReference");

    internal string ShortcutCaption(KeyboardShortcut shortcut, bool eitherAlt)
    {
        if (shortcut.MainKey == KeyCode.None)
            return this["notSet"];

        string caption = shortcut.Serialize();
        if (eitherAlt && shortcut.MainKey is KeyCode.LeftAlt or KeyCode.RightAlt)
            return "Alt" + caption.Substring(shortcut.MainKey.ToString().Length);
        return caption;
    }

    // 已带任一登记语言的前缀时保留原房名。
    internal string WithLateJoinPrefix(string name)
    {
        const string prefixKey = "midRunRoomNamePrefix";
        if (string.IsNullOrWhiteSpace(name))
            return name;

        foreach (var option in UiLanguage.Options)
            if (option.Strings.TryGetValue(prefixKey, out var prefix) && name.StartsWith(prefix, StringComparison.Ordinal))
                return name;

        return $"{this[prefixKey]} {name}";
    }

    internal string MapName(Level level) => LocalizedName(UiLanguage.NameKind.Map, level.name, level.NarrativeNameLocalized,
        string.IsNullOrWhiteSpace(level.NarrativeName) ? level.name : level.NarrativeName);

    internal string EnemyName(EnemyParent? enemy, string fallback) => LocalizedName(UiLanguage.NameKind.Enemy,
        enemy ? enemy!.name : fallback, enemy ? enemy!.enemyNameLocalized : null,
        enemy && !string.IsNullOrWhiteSpace(enemy!.enemyName) ? enemy.enemyName : WithoutCloneSuffix(fallback));

    internal string ItemName(string prefabName, Item? definition) => ItemName(prefabName, definition, null);

    // 场上列表和头顶标签共用对象名称，缺少原版物品定义时保留类别名称。
    internal string SceneItemName(SceneItems.Entry item)
    {
        string? fallback = item.Category switch
        {
            SceneItems.Kind.Orb => this["sceneItemOrb"],
            SceneItems.Kind.CosmeticBox => this["sceneItemCosmeticBox"],
            SceneItems.Kind.Vehicle when !item.Definition => this[item.Object.TryGetComponent<ItemVehicle>(out _)
                ? "itemDriveableVehicles" : "itemHandCarts"],
            _ => null
        };
        return ItemName(item.Object.name, item.Definition, fallback);
    }

    private string ItemName(string prefabName, Item? definition, string? fallback) =>
        LocalizedName(UiLanguage.NameKind.Item, prefabName, definition ? definition!.itemNameLocalized : null,
            definition && !string.IsNullOrWhiteSpace(definition!.itemName)
                ? definition.itemName : fallback ?? WithoutCloneSuffix(prefabName));

    // 补充词条可按游戏本地化键或预制体名登记。原版表也缺译时使用对象原名。
    private string LocalizedName(UiLanguage.NameKind kind, string prefabName, LocalizedAsset? asset, string fallback)
    {
        var reference = asset ? LocalizedReference?.GetValue(asset) as LocalizedString : null;
        if (Language.Names != null && Language.Names.TryGetValue(kind, out var names))
        {
            string? key = reference?.TableEntryReference.Key;
            if (string.IsNullOrEmpty(key) && reference?.TableEntryReference.KeyId is long id && id != 0)
                key = id.ToString(CultureInfo.InvariantCulture);
            if (key != null && names.TryGetValue(key, out var supplement))
                return supplement;
            if (names.TryGetValue(WithoutCloneSuffix(prefabName), out supplement))
                return supplement;
        }

        var manager = LocalizationManager.instance;
        if (reference != null && manager
            && manager.Locales.TryGetValue(Language.GameLocale, out var locale) && locale && locale.LocaleReference)
        {
            var entry = LocalizationSettings.StringDatabase.GetTableEntry(
                reference.TableReference, reference.TableEntryReference, locale.LocaleReference, FallbackBehavior.DontUseFallback);
            string? localized = entry.Entry?.GetLocalizedString();
            if (!string.IsNullOrWhiteSpace(localized))
                return localized;
        }
        return fallback;
    }

    private static string WithoutCloneSuffix(string name)
    {
        const string cloneSuffix = "(Clone)";
        return name.EndsWith(cloneSuffix, StringComparison.Ordinal)
            ? name.Substring(0, name.Length - cloneSuffix.Length).TrimEnd() : name;
    }

    // 游戏尚未初始化语言时，先按系统界面语言选择，原版语言就绪后由菜单重建。
    internal static UiLanguage ResolveLanguage(string preference)
    {
        if (preference != UiLanguage.Auto)
            return UiLanguage.Resolve(preference, null);

        var manager = LocalizationManager.instance;
        var locale = manager ? manager.ActiveLocale : null;
        string code = locale && locale.LocaleReference
            ? locale.LocaleReference.Identifier.Code
            : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return UiLanguage.Resolve(preference, code);
    }

    internal UiText(UiLanguage language) => Language = language;

    public string this[string key] => Language.Strings.TryGetValue(key, out var value) ? value : EnglishText.Strings[key];

    public string Format(string key, int value) => string.Format(CultureInfo.CurrentCulture, this[key], value);
    public string Format(string key, string value) => string.Format(CultureInfo.CurrentCulture, this[key], value);
    public string Format(string key, string first, string second) => string.Format(CultureInfo.CurrentCulture, this[key], first, second);
    public string Format(string key, int first, int second) => string.Format(CultureInfo.CurrentCulture, this[key], first, second);
    public string Format(string key, string first, int second) => string.Format(CultureInfo.CurrentCulture, this[key], first, second);
}
