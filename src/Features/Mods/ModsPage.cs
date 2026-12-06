using System;
using System.Globalization;
using System.Linq;
using BepInEx.Configuration;
using RoomTools.Localization;
using RoomTools.Mods;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.Fields.TextFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Mods;

internal sealed class ModsPage : VisualElement
{
    private readonly UiText text;
    private readonly ScrollView modList;
    private readonly ScrollView configList;
    private readonly DetailPanel details;
    private readonly Label status;
    private LoadedMod? selected;

    internal ModsPage(UiText text)
    {
        this.text = text;
        style.flexGrow = 1;
        style.minHeight = 0;
        Add(new WorkspaceHeader(text["modsTitle"]));
        var workspace = new SplitWorkspace();
        Add(workspace);
        // 模组配置说明较长，给右侧详情保留更多宽度，减少说明文字被迫换行。
        workspace.ListPane.style.flexGrow = 0.38f;
        workspace.DetailPane.style.flexGrow = 0.62f;
        modList = MakeScrollView(page: true);
        workspace.ListPane.Add(modList);
        details = new DetailPanel();
        workspace.DetailPane.Add(details);
        configList = MakeScrollView(page: true);
        details.AddContent(configList);
        status = MakeLabel(string.Empty, SmallText, Muted);
        status.style.whiteSpace = WhiteSpace.Normal;
        Add(status);
        Refresh();
    }

    internal void Refresh()
    {
        var listContent = new VisualElement();
        var detailContent = new VisualElement();
        try
        {
            var loaded = ModCatalog.ReadLoaded();
            if (selected != null)
                selected = loaded.FirstOrDefault(mod => mod.Id == selected.Id);

            BuildInstalledList(listContent, loaded);
            if (selected is { } current)
                AddConfigCard(detailContent, current);
            else
                detailContent.Add(new PermissionHint(text["modsSelectHint"]));

            AddRecommendedList(listContent);
            listContent.style.flexGrow = 1;
            listContent.style.minWidth = 0;
            listContent.style.flexShrink = 0;
            detailContent.style.flexGrow = 1;
            detailContent.style.minWidth = 0;
            detailContent.style.flexShrink = 0;

            modList.Clear();
            configList.Clear();
            modList.Add(listContent);
            configList.Add(detailContent);
            status.text = selected == null ? text["modsSelectHint"] : text["modsConfigHint"];
        }
        catch (Exception error)
        {
            status.text = text["modsConfigFailed"];
            Debug.LogException(error);
        }
    }

    private void AddRecommendedList(VisualElement parent)
    {
        var recommended = new SectionCard(text["modsRecommended"]);
        foreach (var mod in ModCatalog.Recommended)
        {
            var row = MakeControlRow(recommended.Body, mod.Name, first: recommended.Body.childCount == 0);
            var installedLabel = MakeStatusBadge();
            bool isInstalled = ModCatalog.IsInstalled(mod.PluginId);
            installedLabel.text = isInstalled ? text["modsInstalledBadge"] : text["modsRecommendedBadge"];
            installedLabel.style.color = isInstalled ? Positive : Muted;
            row.Add(installedLabel);
            var description = MakeLabel(mod.Description, SmallText, Muted);
            description.style.whiteSpace = WhiteSpace.Normal;
            description.style.flexGrow = 1;
            row.Add(description);
            row.Add(MakeButton(text["modsOpenLink"], () => Application.OpenURL(mod.Link)));
        }
        parent.Add(recommended);
    }

    private void BuildInstalledList(VisualElement parent, System.Collections.Generic.IReadOnlyList<LoadedMod> loaded)
    {
        var installed = new SectionCard(text["modsInstalled"]);
        foreach (var mod in loaded)
        {
            var row = MakeControlRow(installed.Body, string.Empty, first: installed.Body.childCount == 0);
            var button = MakeButton($"{mod.Name} · {mod.Version}", () =>
            {
                selected = mod;
                Refresh();
            });
            button.style.flexGrow = 1;
            button.style.minWidth = 160;
            row.Add(button);
            if (selected?.Id == mod.Id)
                SetButtonSelected(button, true, Surface, AccentBackground);
        }
        if (loaded.Count == 0)
            installed.AddContent(MakeLabel(text["modsNoneInstalled"], BodyText, Muted));
        parent.Add(installed);
    }

    private void AddConfigCard(VisualElement parent, LoadedMod mod)
    {
        var card = new SectionCard(string.Format(CultureInfo.CurrentCulture, text["modsConfigTitle"], mod.Name));
        card.style.flexShrink = 0;
        card.style.width = Length.Percent(100);
        if (mod.Config == null)
        {
            card.AddContent(MakeLabel(text["modsConfigUnavailable"], BodyText, Muted));
            parent.Add(card);
            return;
        }

        var entries = ModConfigReader.Read(mod).ToArray();
        foreach (var group in entries.GroupBy(entry => entry.Key.Section, StringComparer.OrdinalIgnoreCase))
        {
            var groupBody = new VisualElement();
            groupBody.style.flexShrink = 0;
            groupBody.style.marginBottom = 10;
            card.AddContent(groupBody);
            var heading = MakeHeading(group.Key, SectionTitle);
            heading.style.marginTop = 4;
            heading.style.marginBottom = 2;
            groupBody.Add(heading);
            foreach (var pair in group)
                AddEntry(groupBody, pair.Value);
        }
        if (entries.Length == 0)
            card.AddContent(MakeLabel(text["modsConfigEmpty"], BodyText, Muted));
        parent.Add(card);
    }

    private void AddEntry(VisualElement parent, ConfigEntryBase entry)
    {
        if (entry.SettingType == typeof(bool) && entry is ConfigEntry<bool> boolean)
        {
            var boolRow = MakeControlRow(parent, entry.Definition.Key, first: parent.childCount == 1);
            AddCompactSwitch(boolRow, string.Empty, boolean.Value, value => Save(entry, value));
            boolRow.Add(MakeButton(text["modsReset"], () => Reset(entry)));
            AddHint(parent, entry);
            return;
        }

        var row = MakeControlRow(parent, entry.Definition.Key, first: parent.childCount == 1);
        if (entry.SettingType.IsEnum)
        {
            var names = Enum.GetNames(entry.SettingType).ToList();
            var dropdown = MakeDropdown(names, Math.Max(0, names.IndexOf(entry.BoxedValue.ToString() ?? string.Empty)), 180);
            dropdown.RegisterValueChangedCallback(change =>
            {
                try { Save(entry, Enum.Parse(entry.SettingType, change.newValue)); }
                catch { dropdown.SetValueWithoutNotify(entry.BoxedValue.ToString()); }
            });
            row.Add(dropdown);
            row.Add(MakeButton(text["modsReset"], () => Reset(entry)));
            AddHint(parent, entry);
            return;
        }

        if (entry.SettingType == typeof(string) || entry.SettingType == typeof(int)
            || entry.SettingType == typeof(float) || entry.SettingType == typeof(double))
        {
            var field = MakeTextField(180, TextAnchor.MiddleLeft);
            field.value = Convert.ToString(entry.BoxedValue, CultureInfo.InvariantCulture) ?? string.Empty;
            field.RegisterCallback<FocusOutEvent>(_ => TrySaveText(entry, field));
            field.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Return)
                    TrySaveText(entry, field);
            });
            row.Add(field);
            row.Add(MakeButton(text["modsReset"], () => Reset(entry)));
            AddHint(parent, entry);
            return;
        }

        row.Add(MakeLabel(text["modsReadOnly"], SmallText, Muted));
        AddHint(parent, entry);
    }

    private void AddHint(VisualElement parent, ConfigEntryBase entry)
    {
        string description = entry.Description.Description;
        string defaultValue = Convert.ToString(entry.DefaultValue, CultureInfo.InvariantCulture) ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(defaultValue))
            description = $"{description} {text.Format("modsDefault", defaultValue)}";
        if (entry.Description.AcceptableValues is { } acceptable)
            description += $" {text["modsAllowed"]} {acceptable}";
        if (string.IsNullOrWhiteSpace(description))
            return;
        var hint = MakeLabel(description, SmallText, Muted);
        hint.style.whiteSpace = WhiteSpace.Normal;
        hint.style.width = Length.Percent(100);
        hint.style.flexShrink = 0;
        hint.style.marginTop = 1;
        hint.style.marginBottom = 8;
        parent.Add(hint);
    }

    private void Reset(ConfigEntryBase entry) => Save(entry, entry.DefaultValue);

    private void TrySaveText(ConfigEntryBase entry, TextField field)
    {
        try
        {
            object value = entry.SettingType == typeof(string) ? field.value
                : entry.SettingType == typeof(int) ? int.Parse(field.value, CultureInfo.InvariantCulture)
                : entry.SettingType == typeof(float) ? float.Parse(field.value, CultureInfo.InvariantCulture)
                : double.Parse(field.value, CultureInfo.InvariantCulture);
            Save(entry, value);
            field.SetValueWithoutNotify(Convert.ToString(entry.BoxedValue, CultureInfo.InvariantCulture));
        }
        catch
        {
            field.SetValueWithoutNotify(Convert.ToString(entry.BoxedValue, CultureInfo.InvariantCulture));
        }
    }

    private void Save(ConfigEntryBase entry, object value)
    {
        status.text = ModConfigReader.TrySave(entry, value) ? text["modsSaved"] : text["modsSaveFailed"];
    }
}
