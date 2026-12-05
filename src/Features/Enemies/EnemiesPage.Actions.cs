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

internal sealed partial class EnemiesPage
{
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
