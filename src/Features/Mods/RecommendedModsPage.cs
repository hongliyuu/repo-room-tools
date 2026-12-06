using RoomTools.Localization;
using RoomTools.Mods;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Mods;

internal sealed class RecommendedModsPage : VisualElement
{
    internal RecommendedModsPage(UiText text)
    {
        style.flexGrow = 1;
        style.minHeight = 0;

        var scroll = MakeScrollView(page: true);
        Add(scroll);
        foreach (var mod in ModCatalog.Recommended)
            AddRecommendation(scroll, text, mod);
    }

    private static void AddRecommendation(VisualElement parent, UiText text, RecommendedMod mod)
    {
        var card = new SectionCard();
        var header = MakeActionRow();
        header.style.justifyContent = Justify.SpaceBetween;

        var title = MakeHeading(mod.Name, SectionTitle);
        title.style.marginBottom = 0;
        title.style.flexGrow = 1;
        header.Add(title);

        var installed = MakeStatusBadge();
        bool isInstalled = ModCatalog.IsInstalled(mod.PluginId);
        installed.text = isInstalled ? text["modsInstalledBadge"] : text["modsRecommendedBadge"];
        installed.style.color = isInstalled ? Positive : Muted;
        header.Add(installed);
        header.Add(MakeButton(text["modsOpenLink"], () => Application.OpenURL(mod.Link)));
        card.AddContent(header);

        var description = MakeLabel(mod.Description, BodyText, Muted);
        description.style.whiteSpace = WhiteSpace.Normal;
        description.style.marginTop = 4;
        card.AddContent(description);
        parent.Add(card);
    }
}
