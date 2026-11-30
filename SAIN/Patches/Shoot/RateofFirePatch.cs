using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using SAIN.Components;
using SPT.Reflection.Patching;
using UnityEngine;
using static SAIN.Helpers.Shoot;

namespace SAIN.Patches.Shoot.RateOfFire;

/// <summary>
/// Fork: a scav does not open fire on the player the instant it sees them. A random delay from the start of each new sighting (see ScavFirstShotDelayMin/Max);
/// skipped once the player has hit it or shot close to it, and for a sighting that follows another by less than 3 s.
/// </summary>
internal static class FirstShotDelay
{
    private class State
    {
        public float Episode = -1f;
        public float Ready;
        public float LastSeen = -999f;
        public float NextLog;
    }

    private static readonly System.Collections.Generic.Dictionary<int, State> _states = [];

    public static bool Holds(BotComponent bot, out float remaining)
    {
        remaining = 0f;
        var fork = SAINPlugin.LoadedPreset.GlobalSettings.Fork;
        if (fork.ScavFirstShotDelayMax <= 0f)
        {
            return false;
        }
        switch (bot.Info.Profile.WildSpawnType)
        {
            case WildSpawnType.assault:
            case WildSpawnType.assaultGroup:
            case WildSpawnType.cursedAssault:
            case WildSpawnType.crazyAssaultEvent:
                break;
            default:
                return false;
        }
        var enemy = bot.GoalEnemy;
        if (enemy == null || !enemy.IsVisible || enemy.EnemyPlayer?.IsYourPlayer != true)
        {
            return false;
        }
        if (!_states.TryGetValue(bot.BotOwner.Id, out State st))
        {
            st = new State();
            _states[bot.BotOwner.Id] = st;
        }
        float now = Time.time;
        float start = enemy.Vision.VisibleStartTime;
        if (start != st.Episode)
        {
            st.Episode = start;
            bool flicker = start - st.LastSeen < 3f;
            float min = Mathf.Min(fork.ScavFirstShotDelayMin, fork.ScavFirstShotDelayMax);
            st.Ready = flicker ? 0f : start + Random.Range(min, fork.ScavFirstShotDelayMax);
        }
        st.LastSeen = now;
        if (enemy.Status.ShotMeRecently || enemy.Status.ShotAtMeRecently)
        {
            return false;
        }
        remaining = st.Ready - now;
        return remaining > 0f;
    }

    public static void Log(BotComponent bot, float remaining)
    {
        if (!SAINPlugin.LoadedPreset.GlobalSettings.Fork.AimAtPlayerLog || !_states.TryGetValue(bot.BotOwner.Id, out State st) || Time.time < st.NextLog)
        {
            return;
        }
        st.NextLog = Time.time + 1f;
        Logger.LogInfoAlways($"[FirstShotDelay] t={Time.time:0.0} {bot.name} [{bot.Info.Profile.WildSpawnType}] sees you but holds fire for {remaining:0.00} s more");
    }
}

public class BotShootPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(ShootData), nameof(ShootData.Shoot));
    }

    [PatchPrefix]
    public static bool PatchPrefix(ShootData __instance, ref bool __result)
    {
        BotOwner botOwner = __instance._owner;
        if (!SAINEnableClass.GetSAIN(botOwner.ProfileId, out BotComponent bot))
        {
            return true;
        }
        __result = false;
        if (__instance.ShootController == null)
        {
            return false;
        }
        BotUnderbarrelLauncherController underbarrelLauncherController = botOwner.WeaponManager.UnderbarrelLauncherController;
        if (underbarrelLauncherController.IsActive)
        {
            if (underbarrelLauncherController.NeedToReload() && !underbarrelLauncherController.TryReload(null))
            {
                underbarrelLauncherController.TryDisable(null);
                return false;
            }
            if (!underbarrelLauncherController.CheckShootAttemptAndDisableIfNeeded())
            {
                return false;
            }
            __instance.nextFingerDownCan = Time.time - 0.1f;
        }
        if (!__instance.Shooting && FirstShotDelay.Holds(bot, out float remaining))
        {
            FirstShotDelay.Log(bot, remaining);
            return false;
        }
        if (!__instance.Shooting && __instance.nextFingerDownCan < Time.time)
        {
            bool fullAuto = bot.Info.WeaponInfo.SelectedFireMode == Weapon.EFireMode.fullauto;
            if (fullAuto)
            {
                __instance.nextFingerUpTime = Time.time + FullAutoBurstLength(bot, bot.DistanceToAimTarget);
            }

            __instance.nextFingerDownCan = Time.time + bot.Info.WeaponInfo.Firerate.CalcFirerateInterval();
            __instance.Shooting = true;
            __instance.timeFingerDown = Time.time;
            __instance.LastTriggerPressd = Time.time;
            __instance.ShootController.IsInLauncherMode();
            __instance.ShootController.SetTriggerPressed(true);
            botOwner.AimingManager.CurrentAiming.TriggerPressedDone();
            __result = true;
            return false;
        }
        return false;
    }
}
