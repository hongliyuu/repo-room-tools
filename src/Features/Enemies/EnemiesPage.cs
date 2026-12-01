using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Enemies;

internal sealed class EnemiesPage : VisualElement
{
    private sealed class EnemyRow : VisualElement
    {
        internal readonly Label NameLabel = MakeLabel(string.Empty, BodyText, Ink);
        internal readonly Label Health = MakeLabel(string.Empty, BodyText, Muted);
        internal readonly Label Distance = MakeLabel(string.Empty, BodyText, Muted);
        internal readonly Button Kill;
        internal readonly Button Protection;
        internal readonly Button Freeze;
        internal EnemyParent? Target;
        internal Enemy? TargetBody;
        internal EnemyHealth? TargetHealth;

        internal EnemyRow(UiText text, Action<EnemyRow> kill, Action<EnemyRow> protect, Action<EnemyRow> freeze)
        {
            StyleListRow(this);
            style.flexDirection = FlexDirection.Row;
            style.alignItems = Align.Center;
            style.paddingLeft = style.paddingRight = 8;
            style.height = 39;
            NameLabel.style.flexGrow = 1;
            NameLabel.style.flexBasis = 0;
            NameLabel.style.minWidth = 0;
            Truncate(NameLabel);
            Health.style.width = 72;
            Distance.style.width = 50;
            Health.style.flexShrink = Distance.style.flexShrink = 0;
            Health.style.marginRight = Distance.style.marginRight = 8;
            Health.style.unityTextAlign = Distance.style.unityTextAlign = TextAnchor.MiddleRight;
            Add(NameLabel);
            Add(Health);
            Add(Distance);
            var actions = MakeActionRow();
            actions.style.flexWrap = Wrap.NoWrap;
            actions.style.flexShrink = 0;
            actions.style.width = 228;
            Freeze = MakeButton(text["enemyFreeze"], () => freeze(this), Surface, Accent);
            Protection = MakeButton(text["sceneItemInvincible"], () => protect(this), Surface, Accent);
            Kill = MakeButton(text["enemyKill"], () => kill(this), ButtonTone.Destructive);
            AddListActionSlot(actions, Freeze);
            AddListActionSlot(actions, Protection);
            AddListActionSlot(actions, Kill);
            Add(actions);
        }
    }

    private readonly UiText text;
    private readonly EnemyHealthSync healthSync;
    private readonly ManualLogSource logger;
    private readonly Action<string, bool> notify;
    private readonly SliderInt multiplier;
    private readonly TextField search;
    private readonly Button killAll;
    private readonly Button freezeAll;
    private readonly Label count;
    private readonly ListView list;
    private readonly InlineConfirmation confirmation;
    private readonly List<(EnemyParent Parent, Enemy Body, EnemyHealth? Health, string Name, string Hp, int? Distance,
        bool CanKill, bool CanProtect, bool Protected, bool CanFreeze, bool Frozen)> entries = new();
    private readonly List<(EnemyParent Parent, Enemy Body, EnemyHealth? Health, string Name, string Hp, int? Distance,
        bool CanKill, bool CanProtect, bool Protected, bool CanFreeze, bool Frozen)> snapshot = new();

    internal EnemiesPage(UiText text, ConfigEntry<int> spawnMultiplier, EnemyHealthSync healthSync,
        ManualLogSource logger, Action<string, bool> notify)
    {
        this.text = text;
        this.healthSync = healthSync;
        this.logger = logger;
        this.notify = notify;
        confirmation = new InlineConfirmation(text["cancel"]);
        style.flexGrow = 1;
        style.minHeight = 0;

        var settings = MakeCard();
        settings.style.flexShrink = 0;
        Add(settings);
        var setting = MakeActionRow();
        setting.style.justifyContent = Justify.SpaceBetween;
        settings.Add(setting);
        var caption = MakeLabel(text["enemySpawnMultiplier"], BodyText, Ink);
        caption.style.marginRight = 12;
        setting.Add(caption);
        var controls = MakeActionRow();
        controls.style.flexWrap = Wrap.NoWrap;
        setting.Add(controls);
        multiplier = MakeNumberControl(string.Empty, spawnMultiplier.Value, 1, EnemyControls.MaximumMultiplier,
            value =>
            {
                if (EnemyControls.SpawnMultiplier != null && EnemyControls.CanConfigure)
                    spawnMultiplier.Value = value;
            });
        multiplier.style.marginTop = 0;
        multiplier.style.width = 160;
        multiplier.labelElement.style.display = DisplayStyle.None;
        multiplier.tooltip = text["enemySpawnNextLevel"];
        controls.Add(multiplier);
        var valueLabel = MakeLabel($"×{multiplier.value}", BodyText, Ink);
        valueLabel.style.width = 38;
        valueLabel.style.unityTextAlign = TextAnchor.MiddleRight;
        controls.Add(valueLabel);
        multiplier.RegisterValueChangedCallback(change => valueLabel.text = $"×{change.newValue}");
        multiplier.schedule.Execute(() =>
            SetSliderReadout(multiplier, valueLabel, RoomStateSync.Read(spawnMultiplier), amount => $"×{amount}")).Every(500);
        var hint = MakeLabel(text["enemySpawnNextLevel"], SmallText, Muted);
        hint.style.whiteSpace = WhiteSpace.Normal;
        settings.Add(hint);

        var card = MakeCard();
        card.style.flexGrow = 1;
        card.style.minHeight = 0;
        card.style.marginBottom = 0;
        Add(card);
        var toolbar = MakeActionRow();
        toolbar.style.flexShrink = 0;
        toolbar.style.marginBottom = 4;
        card.Add(toolbar);
        search = MakeTextField(230, TextAnchor.MiddleLeft);
        search.textEdition.placeholder = search.tooltip = text["enemySearch"];
        search.style.flexShrink = 1;
        search.style.minWidth = 130;
        search.style.marginRight = 8;
        search.style.marginBottom = 4;
        toolbar.Add(search);
        freezeAll = MakeButton(text["enemyFreezeAll"], ToggleFreezeAll, Surface, Accent);
        freezeAll.style.marginBottom = 4;
        freezeAll.tooltip = text["enemyFreezeAllHint"];
        toolbar.Add(freezeAll);
        killAll = MakeButton(text["enemyKillAll"], null, ButtonTone.Destructive);
        killAll.style.marginBottom = 4;
        killAll.tooltip = text["enemyKillAllHint"];
        killAll.clicked += () =>
        {
            if (!confirmation.TryConfirm(killAll))
                confirmation.Arm(killAll, text["enemyConfirmKillAll"], KillAll, showCancel: false);
        };
        toolbar.Add(killAll);
        count = MakeLabel(string.Empty, SmallText, Muted);
        count.style.marginBottom = 6;
        card.Add(count);

        list = new ListView
        {
            itemsSource = entries,
            fixedItemHeight = 39,
            selectionType = SelectionType.None,
            makeItem = () => new EnemyRow(text, row => KillOne(row.Target, row.TargetHealth),
                row => ToggleProtection(row.Target, row.TargetHealth), ToggleFreeze),
            bindItem = BindRow
        };
        list.style.flexGrow = 1;
        list.style.minHeight = 0;
        StyleListView(list);
        card.Add(list);
        search.RegisterValueChangedCallback(_ =>
        {
            ResetConfirmation();
            Filter();
            if (entries.Count > 0)
                list.ScrollToItem(0);
        });
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        RegisterCallback<DetachFromPanelEvent>(_ => ResetConfirmation());
    }

    internal void Refresh()
    {
        SetControlEnabled(multiplier, EnemyControls.SpawnMultiplier != null && EnemyControls.CanConfigure);
        bool canKill = EnemyControls.CanKillInLevel;
        var director = EnemyDirector.instance;
        var local = SceneItems.CanRead ? SemiFunc.PlayerAvatarLocal() : null;
        snapshot.Clear();
        if (SceneItems.CanRead && SemiFunc.RunIsLevel() && director)
        {
            foreach (var parent in director.enemiesSpawned)
            {
                if (!EnemyHealthSync.IsSpawned(parent) || !parent.isActiveAndEnabled
                    || parent.GetComponentInChildren<Enemy>() is not { } body || !body)
                    continue;
                body.TryGetComponent<EnemyHealth>(out var health);
                if (EnemyControls.IsDyingOrDead(health))
                    continue;
                var anchor = body.CenterTransform ? body.CenterTransform : body.transform;
                int? distance = local ? Mathf.RoundToInt(Vector3.Distance(local.transform.position, anchor.position)) : null;
                string hp = health && healthSync.Read(health) is { } value ? $"{value.Current}/{value.Max}" : "—";
                snapshot.Add((parent, body, health, text.EnemyName(parent, parent.gameObject.name), hp, distance,
                    canKill && EnemyControls.CanKill(health), canKill && EnemyControls.CanProtect(health),
                    EnemyControls.IsProtected(health), canKill && EnemyControls.CanFreeze(parent, body, health),
                    EnemyControls.IsFrozen(body)));
            }
        }

        bool hasTargets = snapshot.Any(entry => entry.CanKill);
        if (!hasTargets)
            ResetConfirmation();
        SetControlEnabled(killAll, hasTargets);
        bool canFreeze = snapshot.Any(entry => entry.CanFreeze);
        bool allFrozen = canFreeze && !snapshot.Any(entry => entry.CanFreeze && !entry.Frozen);
        freezeAll.text = text[allFrozen ? "enemyUnfreezeAll" : "enemyFreezeAll"];
        SetButtonSelected(freezeAll, allFrozen, Surface, AccentBackground);
        SetControlEnabled(freezeAll, canFreeze);
        Filter();
    }

    private void Filter()
    {
        string query = search.value?.Trim() ?? string.Empty;
        var visible = query.Length == 0 ? snapshot : snapshot.Where(entry =>
            entry.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || entry.Parent.enemyName?.Contains(query, StringComparison.OrdinalIgnoreCase) == true).ToList();
        if (!entries.SequenceEqual(visible))
        {
            entries.Clear();
            entries.AddRange(visible);
            list.RefreshItems();
        }

        count.text = snapshot.Count == 0 ? text["enemyListEmpty"]
            : entries.Count == 0 ? text["enemySearchEmpty"]
            : text.Format("enemyListCount", entries.Count);
    }

    private void BindRow(VisualElement element, int index)
    {
        var row = (EnemyRow)element;
        var entry = entries[index];
        row.Target = entry.Parent;
        row.TargetBody = entry.Body;
        row.TargetHealth = entry.Health;
        row.NameLabel.text = row.NameLabel.tooltip = entry.Name;
        row.Health.text = entry.Hp;
        row.Health.tooltip = text["labelsEnemyHealth"];
        row.Distance.text = entry.Distance is int distance ? text.Format("sceneItemDistance", distance) : "—";
        row.Freeze.text = text[entry.Frozen ? "enemyUnfreeze" : "enemyFreeze"];
        SetButtonSelected(row.Freeze, entry.Frozen, Surface, AccentBackground);
        SetControlEnabled(row.Freeze, entry.CanFreeze);
        SetButtonSelected(row.Protection, entry.Protected, Surface, AccentBackground);
        SetControlEnabled(row.Protection, entry.CanProtect);
        row.Protection.tooltip = text[entry.Protected ? "enemyRemoveProtection" : "sceneItemInvincible"];
        SetControlEnabled(row.Kill, entry.CanKill);
        row.Kill.tooltip = entry.Protected ? text["enemyRemoveProtection"] : string.Empty;
    }

    private void ToggleProtection(EnemyParent? target, EnemyHealth? health)
    {
        bool enable = !EnemyControls.IsProtected(health);
        bool changed = CanEditTarget(target) && EnemyControls.SetProtected(health, enable);
        string result = changed ? enable ? "enemyProtected" : "enemyProtectionRemoved" : "enemyProtectionUnavailable";
        notify(text[result], changed);
        Refresh();
    }

    private void ToggleFreeze(EnemyRow row)
    {
        bool enable = !EnemyControls.IsFrozen(row.TargetBody);
        bool changed = CanEditTarget(row.Target) && EnemyControls.SetFrozen(row.Target, row.TargetBody, row.TargetHealth, enable);
        notify(changed ? text.Format(enable ? "enemiesFrozen" : "enemiesUnfrozen", 1) : text["enemyFreezeUnavailable"], changed);
        Refresh();
    }

    private void ToggleFreezeAll()
    {
        Refresh();
        bool enable = snapshot.Any(entry => entry.CanFreeze && !entry.Frozen);
        int changed = 0;
        foreach (var entry in snapshot)
            if (entry.CanFreeze && entry.Frozen != enable
                && EnemyControls.SetFrozen(entry.Parent, entry.Body, entry.Health, enable))
                changed++;
        notify(changed > 0 ? text.Format(enable ? "enemiesFrozen" : "enemiesUnfrozen", changed)
            : text["enemyFreezeUnavailable"], changed > 0);
        Refresh();
    }

    private void KillOne(EnemyParent? target, EnemyHealth? health)
    {
        bool killed = TryKill(target, health);
        notify(text[killed ? "enemyKilled" : "enemyKillUnavailable"], killed);
        Refresh();
    }

    private void KillAll()
    {
        Refresh();
        int killed = 0;
        foreach (var entry in snapshot)
            if (entry.CanKill && TryKill(entry.Parent, entry.Health))
                killed++;
        notify(killed > 0 ? text.Format("enemiesKilled", killed) : text["enemyKillUnavailable"], killed > 0);
        Refresh();
    }

    private bool TryKill(EnemyParent? target, EnemyHealth? health)
    {
        if (!CanEditTarget(target))
            return false;
        try
        {
            if (!EnemyControls.TryKill(health))
                return false;
            EnemyControls.PreventRespawnAfterMenuKill(target!);
            return true;
        }
        catch (Exception error)
        {
            logger.LogWarning($"Could not kill {target!.name}: {error.GetBaseException().Message}");
            return false;
        }
    }

    private static bool CanEditTarget(EnemyParent? target) => EnemyControls.CanKillInLevel && target
        && EnemyHealthSync.IsSpawned(target) && EnemyDirector.instance && EnemyDirector.instance.enemiesSpawned.Contains(target);

    internal void ResetConfirmation() => confirmation.Reset();
}
