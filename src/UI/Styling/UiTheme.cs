using System;
using System.Linq;
using UnityEngine;

namespace RoomTools.UI.Styling;

internal sealed class UiTheme
{
    internal static readonly UiTheme[] Options =
    {
        new("skyBlue", "themeSkyBlue", new Color32(0, 155, 226, 255), new Color32(0, 98, 149, 255)),
        new("jadeGreen", "themeJadeGreen", new Color32(36, 157, 120, 255), new Color32(12, 106, 79, 255)),
        new("irisPurple", "themeIrisPurple", new Color32(144, 112, 210, 255), new Color32(94, 62, 159, 255))
    };

    internal static readonly string[] Keys = Options.Select(theme => theme.Key).ToArray();
    internal static UiTheme Default => Options[0];

    private UiTheme(string key, string caption, Color tint, Color accent)
    {
        Key = key;
        Caption = caption;
        Tint = tint;
        Accent = accent;
        Selection = Color.Lerp(Color.white, tint, 0.12f);
    }

    internal string Key { get; }
    internal string Caption { get; }
    internal Color Tint { get; }
    internal Color Accent { get; }
    internal Color Selection { get; }

    internal static int IndexOf(string key) => Math.Max(0, Array.IndexOf(Keys, key));
}
