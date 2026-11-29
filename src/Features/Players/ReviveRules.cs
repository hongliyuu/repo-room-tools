using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using RoomTools.Localization;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Players;

internal sealed class ReviveRules
{
    private readonly ConfigEntry<bool> autoRevive;
    private readonly ConfigEntry<int> delay;
    private readonly ConfigEntry<int> health;
    private readonly Dictionary<int, float> deadlines = new();
    private readonly HashSet<int> ready = new();

    internal ReviveRules(ConfigFile config)
    {
        autoRevive = config.Bind("Revival", "Automatic", false, "Revive dead players during an active level.");
        delay = config.Bind("Revival", "Delay", 5,
            new ConfigDescription("Seconds after the player's death sequence finishes.", new AcceptableValueRange<int>(1, 60)));
        health = config.Bind("Revival", "Health", 1,
            new ConfigDescription("Health after manual or automatic revival.", new AcceptableValueRange<int>(1, 100)));
        autoRevive.SettingChanged += (_, _) => Reset();
    }

    internal int Health => health.Value;
    internal bool Automatic => autoRevive.Value;

    internal VisualElement MakeControls(UiText text)
    {
        var section = new VisualElement();
        var controls = MakeCard();
        controls.style.display = DisplayStyle.None;
        var collapsed = MakeCard();
        collapsed.style.paddingTop = collapsed.style.paddingBottom = 2;
        var row = MakeControlRow(collapsed, text["reviveRules"], first: true);
        var expand = MakeButton(text["editReviveRules"], () =>
            controls.style.display = controls.style.display == DisplayStyle.None ? DisplayStyle.Flex : DisplayStyle.None,
            AccentBackground, Accent);
        row.Add(expand);
        section.Add(collapsed);
        section.Add(controls);
        var toggle = MakeButton(string.Empty, () => autoRevive.Value = !autoRevive.Value, WindowBackground, Ink);
        toggle.style.alignSelf = Align.FlexStart;
        controls.Add(toggle);
        var delayControl = MakeNumberControl(text["reviveDelay"], delay.Value, 1, 60, value => delay.Value = value);
        controls.Add(delayControl);
        controls.Add(MakeNumberControl(text["reviveHealth"], health.Value, 1, 100, value => health.Value = value));
        UpdateToggle();
        section.RegisterCallback<AttachToPanelEvent>(_ =>
        {
            autoRevive.SettingChanged += OnReviveChanged;
            UpdateToggle();
        });
        section.RegisterCallback<DetachFromPanelEvent>(_ => autoRevive.SettingChanged -= OnReviveChanged);
        return section;

        void OnReviveChanged(object? sender, EventArgs args) => UpdateToggle();

        void UpdateToggle()
        {
            toggle.text = autoRevive.Value ? text["autoReviveOn"] : text["autoReviveOff"];
            SetControlEnabled(delayControl, autoRevive.Value);
        }
    }

    internal void Tick(IReadOnlyList<PlayerSummary> players, float now, Action<PlayerSummary> revive)
    {
        if (!Automatic)
            return;

        ready.Clear();
        foreach (var player in players)
        {
            if (!player.CanRevive || !ready.Add(player.AvatarId))
                continue;
            if (!deadlines.TryGetValue(player.AvatarId, out float deadline))
                deadlines[player.AvatarId] = now + delay.Value;
            else if (now >= deadline)
            {
                deadlines[player.AvatarId] = float.PositiveInfinity;
                revive(player);
            }
        }

        if (deadlines.Count != ready.Count || !ready.IsSupersetOf(deadlines.Keys))
        {
            foreach (int id in new List<int>(deadlines.Keys))
            {
                if (!ready.Contains(id))
                    deadlines.Remove(id);
            }
        }
    }

    internal void Reset() => deadlines.Clear();
}
