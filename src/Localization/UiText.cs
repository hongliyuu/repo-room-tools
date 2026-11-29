using System.Collections.Generic;
using System.Globalization;

namespace RoomTools.Localization;

internal sealed class UiText
{
    private static readonly Dictionary<string, string> English = new()
    {
        ["players"] = "Players",
        ["count"] = "{0} players",
        ["close"] = "Close",
        ["host"] = "Host",
        ["guest"] = "Player",
        ["empty"] = "Waiting for players",
        ["unnamed"] = "Unnamed player",
        ["settings"] = "Settings",
        ["toggleShortcut"] = "Open / close RoomTools",
        ["pressKey"] = "Press a key",
        ["captureHint"] = "Esc to cancel",
        ["notSet"] = "Not set",
        ["shortcutSaveFailed"] = "The shortcut changed for this session. Saving failed.",
    };

    private static readonly Dictionary<string, string> Chinese = new()
    {
        ["players"] = "玩家",
        ["count"] = "{0} 人",
        ["close"] = "关闭",
        ["host"] = "房主",
        ["guest"] = "玩家",
        ["empty"] = "等待玩家加入",
        ["unnamed"] = "未命名玩家",
        ["settings"] = "设置",
        ["toggleShortcut"] = "开关 RoomTools",
        ["pressKey"] = "按下新按键",
        ["captureHint"] = "按 Esc 取消",
        ["notSet"] = "未设置",
        ["shortcutSaveFailed"] = "快捷键在本次游戏中已生效，保存失败。",
    };

    private readonly Dictionary<string, string> strings;

    public UiText(string language)
    {
        strings = language == "zh" ? Chinese : English;
    }

    public string this[string key] => strings.TryGetValue(key, out var value) ? value : English[key];

    public string Format(string key, int value) => string.Format(CultureInfo.CurrentCulture, this[key], value);
}
