using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using Photon.Pun;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Controls.SearchFilters;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Enemies;

internal sealed class EnemiesPage : VisualElement
{
    private const int ActionWidth = 4 * ObjectListColumns.ActionSlotWidth;

    private sealed class EnemyRow : VisualElement
    {
        internal readonly ObjectListColumns Cells;
        internal readonly Button GoTo;
        internal readonly Button Kill;
        internal readonly Button Protection;
        internal readonly Button Freeze;
        internal EnemyParent? Target;
        internal Enemy? TargetBody;
        internal EnemyHealth? TargetHealth;

        internal EnemyRow(UiText text, Action<EnemyRow> kill, Action<EnemyRow> protect, Action<EnemyRow> freeze,
            Action<EnemyRow> goTo)
        {
            Cells = MakeColumns(text, heading: false);
            Cells.style.flexGrow = 1;
            Add(Cells);
            GoTo = MakeButton(text["sceneObjectGoTo"], () => goTo(this), ButtonTone.Primary);
            Freeze = MakeButton(text["enemyFreeze"], () => freeze(this), Surface, Accent);
            Protection = MakeButton(text["sceneItemInvincible"], () => protect(this), Surface, Accent);
            Kill = MakeButton(text["enemyKill"], () => kill(this), ButtonTone.Destructive);
            AddListActionSlot(Cells.Actions, GoTo);
            AddListActionSlot(Cells.Actions, Freeze);
            AddListActionSlot(Cells.Actions, Protection);
            AddListActionSlot(Cells.Actions, Kill);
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
    private bool compact;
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
        style.flexGrow = 1;
        style.minHeight = 0;

        var settings = MakeCard();
        settings.style.flexShrink = 0;
        Add(settings);
        var (slider, valueLabel) = AddSliderRow(settings, text["enemySpawnMultiplier"], spawnMultiplier.Value, 1,
            EnemyControls.MaximumMultiplier, FormatMultiplier,
            value =>
            {
                if (EnemyControls.SpawnMultiplier != null && EnemyControls.CanConfigure)
                    spawnMultiplier.Value = value;
            }, first: true);
        multiplier = slider;
        multiplier.tooltip = text["enemySpawnNextLevel"];
        multiplier.schedule.Execute(() =>
            SetSliderReadout(multiplier, valueLabel, RoomStateSync.Read(spawnMultiplier), FormatMultiplier)).Every(500);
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
        search = AddSearch(toolbar, text["enemySearch"]);
        search.style.minWidth = 130;
        search.style.marginRight = 8;
        search.style.marginBottom = 4;
        freezeAll = MakeButton(text["enemyFreezeAll"], ToggleFreezeAll, Surface, Accent);
        freezeAll.style.marginBottom = 4;
        freezeAll.tooltip = text["enemyFreezeAllHint"];
        toolbar.Add(freezeAll);
        killAll = MakeButton(text["enemyKillAll"], null, ButtonTone.Destructive);
        killAll.style.marginBottom = 4;
        killAll.style.marginLeft = 8;
        killAll.tooltip = text["enemyKillAllHint"];
        killAll.clicked += () => ConfirmationOverlay.Show(killAll, text["enemyConfirmKillAll"], KillAll, text["enemyKillAllHint"]);
        toolbar.Add(killAll);
        count = MakeLabel(string.Empty, SmallText, Muted);
        count.style.marginBottom = 6;
        card.Add(count);

        var heading = MakeColumns(text, heading: true);
        card.Add(heading);
        list = new ListView
        {
            itemsSource = entries,
            fixedItemHeight = ObjectListRowHeight,
            selectionType = SelectionType.None,
            makeItem = () => new EnemyRow(text, row => KillOne(row.Target, row.TargetHealth),
                row => ToggleProtection(row.Target, row.TargetHealth), ToggleFreeze, GoTo),
            bindItem = BindRow,
            unbindItem = UnbindRow
        };
        list.style.flexGrow = 1;
        list.style.minHeight = 0;
        StyleListView(list);
        card.Add(list);
        heading.FitToList(list, ActionWidth + 260, stacked =>
        {
            compact = stacked;
            list.Query<EnemyRow>().ForEach(row => row.Cells.Arrange(compact));
        });
        search.RegisterValueChangedCallback(_ =>
        {
            ResetConfirmation();
            Filter();
            if (entries.Count > 0)
                list.ScrollToItem(0);
        });
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());

        static string FormatMultiplier(int amount) => $"×{amount}";
    }

    private static ObjectListColumns MakeColumns(UiText text, bool heading) =>
        new(ActionWidth, heading, heading ? text["sceneObjectName"] : "", heading ? text["sceneObjectActions"] : "",
            (72, heading ? text["labelsHealth"] : ""), (65, heading ? text["sceneObjectDistance"] : ""));

    internal void Refresh()
    {
        SetControlEnabled(multiplier, EnemyControls.SpawnMultiplier != null
            && (EnemyControls.CanConfigure || RoomAdmins.Instance?.CanRequest == true));
        bool admin = RoomAdmins.Instance?.CanRequest == true;
        bool canKill = EnemyControls.CanKillInLevel || admin;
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
                    (canKill && EnemyControls.CanKill(health)) || admin,
                    (canKill && EnemyControls.CanProtect(health)) || admin,
                    EnemyControls.IsProtected(health), (canKill && EnemyControls.CanFreeze(parent, body, health)) || admin,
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

    // 行复用时重绑当前怪物，按钮从行上读取目标并在操作入口重新校验。
    private void BindRow(VisualElement element, int index)
    {
        var row = (EnemyRow)element;
        var entry = entries[index];
        row.Target = entry.Parent;
        row.TargetBody = entry.Body;
        row.TargetHealth = entry.Health;
        row.Cells.Arrange(compact);
        row.Cells.NameLabel.text = row.Cells.NameLabel.tooltip = entry.Name;
        row.Cells.Metrics[0].text = entry.Hp;
        row.Cells.Metrics[0].tooltip = text["labelsEnemyHealth"];
        row.Cells.Metrics[1].text = entry.Distance is int distance ? text.Format("sceneItemDistance", distance) : "—";
        row.Freeze.text = text[entry.Frozen ? "enemyUnfreeze" : "enemyFreeze"];
        row.Freeze.tooltip = row.Freeze.text;
        SetButtonSelected(row.Freeze, entry.Frozen, Surface, AccentBackground);
        SetControlEnabled(row.Freeze, entry.CanFreeze);
        SetButtonSelected(row.Protection, entry.Protected, Surface, AccentBackground);
        SetControlEnabled(row.Protection, entry.CanProtect);
        row.Protection.tooltip = text[entry.Protected ? "enemyRemoveProtection" : "sceneItemInvincible"];
        bool canGo = PlayerRoster.CanMoveNear(entry.Body) || RoomAdmins.Instance?.CanRequest == true;
        SetControlEnabled(row.GoTo, canGo);
        row.GoTo.tooltip = text[canGo ? "sceneObjectGoTo" : "playerActionUnavailable"];
        SetControlEnabled(row.Kill, entry.CanKill);
        row.Kill.tooltip = entry.Protected ? text["enemyRemoveProtection"] : row.Kill.text;
    }

    private static void UnbindRow(VisualElement element, int _)
    {
        var row = (EnemyRow)element;
        row.Target = null;
        row.TargetBody = null;
        row.TargetHealth = null;
    }

    private void GoTo(EnemyRow row)
    {
        if (SendAdmin(row, RoomAdmins.WorldAction.EnemyGoTo))
            return;
        string? error = PlayerRoster.TryMoveNear(row.TargetBody);
        notify(text[error ?? "playerMoveSent"], error == null);
        Refresh();
    }

    private void ToggleProtection(EnemyParent? target, EnemyHealth? health)
    {
        if (SendAdmin(target, null, RoomAdmins.WorldAction.EnemyProtect))
            return;
        bool enable = !EnemyControls.IsProtected(health);
        bool changed = CanEditTarget(target) && EnemyControls.SetProtected(health, enable);
        string result = changed ? enable ? "enemyProtected" : "enemyProtectionRemoved" : "enemyProtectionUnavailable";
        notify(text[result], changed);
        Refresh();
    }

    private void ToggleFreeze(EnemyRow row)
    {
        if (SendAdmin(row, RoomAdmins.WorldAction.EnemyFreeze))
            return;
        bool enable = !EnemyControls.IsFrozen(row.TargetBody);
        bool changed = CanEditTarget(row.Target) && EnemyControls.SetFrozen(row.Target, row.TargetBody, row.TargetHealth, enable);
        notify(changed ? text.Format(enable ? "enemiesFrozen" : "enemiesUnfrozen", 1) : text["enemyFreezeUnavailable"], changed);
        Refresh();
    }

    private void ToggleFreezeAll()
    {
        Refresh();
        if (RoomAdmins.Instance is { } admins && admins.CanRequest)
        {
            bool freeze = snapshot.Any(entry => entry.CanFreeze && !entry.Frozen);
            var views = snapshot.Where(entry => entry.CanFreeze).Select(entry => EnemyViewId(entry.Parent, entry.Body))
                .Where(id => id > 0).ToArray();
            string sent = admins.SendWorldBatch(views,
                freeze ? RoomAdmins.WorldAction.EnemyFreezeOn : RoomAdmins.WorldAction.EnemyFreezeOff);
            notify(text[sent], sent == "adminRequestSent");
            return;
        }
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
        if (SendAdmin(target, null, RoomAdmins.WorldAction.EnemyKill))
            return;
        bool killed = TryKill(target, health);
        notify(text[killed ? "enemyKilled" : "enemyKillUnavailable"], killed);
        Refresh();
    }

    private static int EnemyViewId(EnemyParent? parent, Enemy? body)
    {
        if (parent && parent.TryGetComponent<PhotonView>(out var parentView))
            return parentView.ViewID;
        return body && body.TryGetComponent<PhotonView>(out var bodyView) ? bodyView.ViewID : 0;
    }

    private bool SendAdmin(EnemyRow row, RoomAdmins.WorldAction action) =>
        SendAdmin(row.Target, row.TargetBody, action);

    private bool SendAdmin(EnemyParent? parent, Enemy? body, RoomAdmins.WorldAction action)
    {
        if (RoomAdmins.Instance is not { } admins || !admins.CanRequest)
            return false;
        int viewId = EnemyViewId(parent, body);
        if (viewId == 0)
            return false;
        string result = admins.SendWorld(viewId, action);
        notify(text[result], result == "adminRequestSent");
        Refresh();
        return true;
    }

    private void KillAll()
    {
        Refresh();
        if (RoomAdmins.Instance is { } admins && admins.CanRequest)
        {
            var views = snapshot.Where(entry => entry.CanKill).Select(entry => EnemyViewId(entry.Parent, entry.Body))
                .Where(id => id > 0).ToArray();
            string sent = admins.SendWorldBatch(views, RoomAdmins.WorldAction.EnemyKill);
            notify(text[sent], sent == "adminRequestSent");
            return;
        }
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

    private void ResetConfirmation() => ConfirmationOverlay.Dismiss(killAll);
}
