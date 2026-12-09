using System.Reflection;
using System.Text;
using EFT;
using HarmonyLib;
using RootMotion.FinalIK;
using SAIN.Components;
using SAIN.Components.PlayerComponentSpace;
using SAIN.Helpers;
using SAIN.Patches.Generic;
using SAIN.Preset.Shared.BotSettings.SAINSettings.Categories;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.SubComponents.CoverFinder;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Shoot.Aim;

/// <summary>
/// This method is usually called by NodeUpdate, we want to remove a few function calls from the original method.
/// </summary>
internal class BotAimSteerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotAimingData), nameof(BotAimingData.LookTo));
    }

    [PatchPrefix]
    public static bool Patch(BotAimingData __instance, Vector3 dir)
    {
        if (!SAINEnableClass.IsBotInCombat(__instance._owner))
        {
            return true;
        }

        return false;
    }
}

/// <summary>
/// In the original method it triggers a bot to set ADS, we control this in sain, and dont want it to override our settings.
/// This is just the original method, but without setting ADS.
/// </summary>
internal class HardAimDisablePatch1 : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotAimingData), nameof(BotAimingData.LoseTarget));
    }

    [PatchPrefix]
    public static bool Patch(BotAimingData __instance)
    {
        if (SAINEnableClass.IsBotInCombat(__instance._owner))
        {
            __instance.Status = AimStatus.NoTarget;
            return false;
        }
        return true;
    }
}

/// <summary>
/// In the original method it triggers a bot to set ADS, we control this in sain, and dont want it to override our settings.
/// This is just the original method, but without setting ADS.
/// </summary>
internal class HardAimDisablePatch2 : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.PropertySetter(typeof(BotAimingData), nameof(BotAimingData.Status));
    }

    [PatchPrefix]
    public static bool Patch(BotAimingData __instance, AimStatus value)
    {
        if (__instance._status == value)
        {
            return false;
        }

        BotOwner botOwner = __instance._owner;
        if (botOwner == null || botOwner.BotState != EBotState.Active)
        {
            return false;
        }

        if (!SAINEnableClass.IsBotInCombat(botOwner))
        {
            return true;
        }

        __instance._status = value;
        return false;
    }
}

internal class PlayerHitReactionDisablePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(HitReaction), nameof(HitReaction.Hit));
    }

    [PatchPrefix]
    public static bool Patch()
    {
        if (!GlobalSettingsClass.Instance.Aiming.HitEffects.HIT_REACTION_TOGGLE)
        {
            return true;
        }
        return false;
    }
}

internal class HitAffectApplyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(AimingAffection), nameof(AimingAffection.Affect));
    }

    [PatchPrefix]
    public static bool Patch(AimingAffection __instance, ref Vector3 __result, Vector3 dir)
    {
        if (!GlobalSettingsClass.Instance.Aiming.HitEffects.HIT_REACTION_TOGGLE)
        {
            return true;
        }
        if (SAINEnableClass.GetSAIN(__instance._owner.ProfileId, out var bot))
        {
            __result = bot.Medical.HitReaction.AimHitEffect.ApplyEffect(dir);
            return false;
        }
        return true;
    }
}

internal class DoHitAffectPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(AimingAffection), nameof(AimingAffection.DoAffection));
    }

    [PatchPrefix]
    public static bool Patch(AimingAffection __instance)
    {
        if (!GlobalSettingsClass.Instance.Aiming.HitEffects.HIT_REACTION_TOGGLE)
        {
            return true;
        }
        if (SAINEnableClass.GetSAIN(__instance._owner.ProfileId, out _))
        {
            return false;
        }
        return true;
    }
}

internal class AimOffsetPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotAimingData), nameof(BotAimingData.UpdateEndTargetPoint));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotAimingData __instance)
    {
        if (!SAINEnableClass.IsBotInCombat(__instance._owner))
        {
            return true;
        }

        // Applies aiming offset, recoil offset, and scatter offsets
        // Default Setup :: Vector3 finalTarget = __instance.RealTargetPoint + badShootOffset + (AimUpgradeByTime * (AimOffset + ___botOwner_0.RecoilData.RecoilOffset));

        float aimUpgradeByTime = __instance._timeCoef;
        Vector3 aimOffset = __instance._offsetStandart;
        Vector3 realTargetPoint = __instance.RealTargetPoint;
        Vector3 result = realTargetPoint + (aimOffset * aimUpgradeByTime);

        // Fork: a mounted grenade launcher gets extra scatter that grows with the distance.
        result += MountedHelpers.GrenadeScatter(__instance._owner, result);

        // Fork: only the head is shootable and the head rules declined it: extra aim error, so the peeking head is rarely hit.
        if (SAINEnableClass.GetSAIN(__instance._owner.ProfileId, out BotComponent bot) && bot.GoalEnemy?.AimTarget != null)
        {
            result += ScavPerShotSpread(__instance, bot, result);
            Vector3 headScatter = bot.GoalEnemy.AimTarget.HeadScatter(result, __instance._owner.WeaponRoot.position);
            result += headScatter;
            bot.GoalEnemy.AimTarget.LogAim(bot, result, realTargetPoint, headScatter);
        }

        FirstSightMissPatch.Apply(__instance, ref result);
        __instance.EndTargetPoint = result;

#if DEBUG
        if (SAINPlugin.LoadedPreset.GlobalSettings.General.Debug.Gizmos.DebugDrawAimGizmos)
        {
            Vector3 weaponRoot = __instance._owner.WeaponRoot.position;
            DebugGizmos.DrawLine(weaponRoot, result, Color.red, 0.02f, 0.25f, true);
            DebugGizmos.DrawSphere(result, 0.025f, Color.red, 10f);
            DebugGizmos.DrawLine(result, realTargetPoint, Color.white, 0.02f, 0.25f, true);
        }
#endif
        return false;
    }

    /// <summary>
    /// Fork: scavs get a fresh random error on every shot instead of one offset held for about a second. A disc perpendicular to the line of fire, radius = the vanilla spread
    /// at this distance times the time coefficient (what the held offset would reach) times ScavPerShotSpread. Rerolled in Recoil.WeaponShot.
    /// </summary>
    private static Vector3 ScavPerShotSpread(BotAimingData aim, BotComponent bot, Vector3 aimPoint)
    {
        float multi = SAINPlugin.LoadedPreset.GlobalSettings.Fork.ScavPerShotSpread;
        if (multi <= 0f)
        {
            return Vector3.zero;
        }
        switch (bot.Info.Profile.WildSpawnType)
        {
            case WildSpawnType.assault:
            case WildSpawnType.assaultGroup:
            case WildSpawnType.cursedAssault:
            case WildSpawnType.crazyAssaultEvent:
                break;
            default:
                return Vector3.zero;
        }
        Vector3 dir = aimPoint - aim._owner.WeaponRoot.position;
        if (dir.sqrMagnitude < 0.01f)
        {
            return Vector3.zero;
        }
        Vector3 right = Vector3.Cross(Vector3.up, dir).normalized;
        if (right == Vector3.zero)
        {
            return Vector3.zero;
        }
        Vector3 up = Vector3.Cross(dir, right).normalized;
        float radius = aim.LastSpreadCount * aim._timeCoef * multi;
        Vector2 jitter = bot.Info.WeaponInfo.Recoil.ShotJitter;
        return (right * jitter.x + up * jitter.y) * radius;
    }

    // Fork: bots whose SAIN layers are not active (the early return above runs the vanilla aim) get the head-only scatter too.
    [PatchPostfix]
    public static void PatchPostfix(BotAimingData __instance)
    {
        if (SAINEnableClass.IsBotInCombat(__instance._owner))
        {
            return;
        }
        if (SAINEnableClass.GetSAIN(__instance._owner.ProfileId, out BotComponent bot) && bot.GoalEnemy?.AimTarget != null)
        {
            Vector3 headScatter = bot.GoalEnemy.AimTarget.HeadScatter(__instance.EndTargetPoint, __instance._owner.WeaponRoot.position);
            if (headScatter != Vector3.zero)
            {
                __instance.EndTargetPoint += headScatter;
                bot.GoalEnemy.AimTarget.LogAim(bot, __instance.EndTargetPoint, __instance.RealTargetPoint, headScatter);
            }
        }
        Vector3 end = __instance.EndTargetPoint;
        FirstSightMissPatch.Apply(__instance, ref end);
        __instance.EndTargetPoint = end;
    }
}

/// <summary>
/// Fork: vanilla makes the first shots at a newly seen player miss by NEXT_SHOT_MISS_Y_OFFSET (1 m) straight UP on top of the chosen aim part. That was made for bots aiming at the chest (the shots fly over the head).
/// With the dynamic aim part (stomach, arms, legs) the same offset lands at 1.5-2 m above the feet: head height. Here the miss keeps its vanilla lifetime (until the next offset recalculation, at most about 1 s)
/// but is a random spot on a ring around the enemy's head (MinRadius to MaxRadius from the head centre, from just below head level on one side over the top to the other side), whatever part was chosen.
/// The spot is rolled once per miss. Without a head position the miss turns sideways instead (same size, perpendicular to the line of fire).
/// </summary>
internal class FirstSightMissPatch : ModulePatch
{
    private const float MinRadius = 0.6f;
    private const float MaxRadius = 1.0f;
    private const float MinAngle = -15f;
    private const float MaxAngle = 195f;

    private sealed class MissSpot
    {
        public float Right;
        public float Up;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BotAimingData, MissSpot> _active = new();

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotAimingData), nameof(BotAimingData.CalcTargetOffset));
    }

    [PatchPrefix]
    public static void Prefix(BotAimingData __instance, out bool __state)
    {
        __state = __instance._nextShotMissCount > 0;
    }

    [PatchPostfix]
    public static void Postfix(BotAimingData __instance, bool __state, ref Vector3 __result)
    {
        // Every offset calculation ends the previous miss; a new one starts only when vanilla just applied it.
        _active.Remove(__instance);
        if (!__state || __result.y < 0.05f)
        {
            return;
        }

        float miss = __result.y;
        __result.y = 0f;
        bool log = SAINPlugin.LoadedPreset.GlobalSettings.Fork.AimAtPlayerLog;
        if (HeadPoint(__instance) != null)
        {
            float angle = Random.Range(MinAngle, MaxAngle) * Mathf.Deg2Rad;
            float radius = Random.Range(MinRadius, MaxRadius);
            // Angle 0 = straight to one side, 90 = straight up, 180 = the other side; the side is mirrored randomly by the sign of cos.
            var spot = new MissSpot { Right = Mathf.Cos(angle) * radius, Up = Mathf.Sin(angle) * radius };
            _active.Add(__instance, spot);
            if (log)
            {
                SAIN.Logger.LogInfoAlways($"[AimLog] t={Time.time:0.0} {__instance._owner.name} first-sight miss: aim held {spot.Right:0.00} m right, {spot.Up:0.00} m up of your head (vanilla: {miss:0.00} m above the chosen part)");
            }
            return;
        }

        Vector3 toTarget = __instance.RealTargetPoint - __instance._myWeapon.position;
        toTarget.y = 0f;
        if (toTarget.sqrMagnitude < 0.01f)
        {
            return;
        }
        Vector3 right = Vector3.Cross(Vector3.up, toTarget.normalized);
        float sign = Random.value < 0.5f ? -1f : 1f;
        Vector3 sideways = right * (sign * miss);
        __result = new Vector3(__result.x + sideways.x, 0f, __result.z + sideways.z);
        if (log)
        {
            SAIN.Logger.LogInfoAlways($"[AimLog] t={Time.time:0.0} {__instance._owner.name} first-sight miss: no head position, {miss:0.00} m up became {miss:0.00} m sideways");
        }
    }

    /// <summary>While a first-sight miss is active, the aim point is the rolled spot beside or above the enemy's head (right is seen from the bot).</summary>
    public static void Apply(BotAimingData data, ref Vector3 aimPoint)
    {
        if (!_active.TryGetValue(data, out MissSpot spot))
        {
            return;
        }
        Vector3? head = HeadPoint(data);
        if (head == null)
        {
            return;
        }
        Vector3 toHead = head.Value - data._myWeapon.position;
        toHead.y = 0f;
        if (toHead.sqrMagnitude < 0.01f)
        {
            return;
        }
        Vector3 right = Vector3.Cross(Vector3.up, toHead.normalized);
        aimPoint = head.Value + right * spot.Right + Vector3.up * spot.Up;
    }

    private static Vector3? HeadPoint(BotAimingData data)
    {
        if (!SAINEnableClass.GetSAIN(data._owner.ProfileId, out BotComponent bot))
        {
            return null;
        }
        var parts = bot.GoalEnemy?.Vision?.EnemyParts?.Parts;
        if (parts == null || !parts.TryGetValue(EBodyPart.Head, out var head) || head?.Transform == null)
        {
            return null;
        }
        return head.Transform.position;
    }
}

public class AimTimePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotAimingData), nameof(BotAimingData.CalcTimeShoot));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotAimingData __instance, float dist, float ang, ref float __result)
    {
        if (!SAINEnableClass.GetSAIN(__instance._owner.ProfileId, out var bot))
        {
            return true;
        }

        __result = CalculateAim(bot, dist, ang, __instance._lastFrameMove, __instance._aimingOnWay, __instance._nextAimingDelay);
        bot.Aim.LastAimTime = __result;

        return false;
    }

    private static float CalculateAim(BotComponent botComponent, float distance, float angle, bool moving, bool panicing, float aimDelay)
    {
        BotOwner botOwner = botComponent.BotOwner;
        StringBuilder stringBuilder = SAINPlugin.LoadedPreset.GlobalSettings.General.Debug.Logs.DebugAimCalculations
            ? new StringBuilder()
            : null;
        stringBuilder?.AppendLine(
            $"Aim Time Calculation for [{botOwner?.name} : {botOwner?.Profile?.Info?.Settings?.Role} : {botOwner?.Profile?.Info?.Settings?.BotDifficulty}]"
        );

        SAINAimingSettings sainAimSettings = botComponent.Info.FileSettings.Aiming;
        BotSettingsComponents fileSettings = botOwner.Settings.FileSettings;

        float baseAimTime = fileSettings.Aiming.BOTTOM_COEF;
        stringBuilder?.AppendLine($"baseAimTime [{baseAimTime}]");
        baseAimTime = CalcCoverMod(baseAimTime, botOwner, botComponent, fileSettings, stringBuilder);
        BotCurvSettings curve = botOwner.Settings.Curv;
        float angleTime = CalcCurveOutput(curve.AimAngCoef, angle, sainAimSettings.AngleAimTimeMultiplier, stringBuilder, "Angle");
        float distanceTime = CalcCurveOutput(
            curve.AimTime2Dist,
            distance,
            sainAimSettings.DistanceAimTimeMultiplier,
            stringBuilder,
            "Distance"
        );
        float calculatedAimTime = CalcAimTime(angleTime, distanceTime, botOwner, stringBuilder);
        calculatedAimTime = CalcPanic(panicing, calculatedAimTime, fileSettings, stringBuilder);

        float timeToAimResult = (baseAimTime + calculatedAimTime + aimDelay);
        stringBuilder?.AppendLine($"timeToAimResult [{timeToAimResult}] (baseAimTime + calculatedAimTime + aimDelay)");

        timeToAimResult = CalcMoveModifier(moving, timeToAimResult, fileSettings, stringBuilder);
        timeToAimResult = CalcADSModifier(botOwner.WeaponManager?.ShootController?.IsAiming == true, timeToAimResult, stringBuilder);
        timeToAimResult = CalcFasterCQB(distance, timeToAimResult, sainAimSettings, stringBuilder);
        timeToAimResult = CalcAttachmentMod(botComponent, timeToAimResult, stringBuilder);
        timeToAimResult = ClampAimTime(timeToAimResult, fileSettings, stringBuilder);

        if (stringBuilder != null && botOwner?.Memory?.GoalEnemy?.Person?.IsYourPlayer == true)
        {
            Logger.LogDebug(stringBuilder.ToString());
        }
        return timeToAimResult;
    }

    private static float CalcAimTime(float angleTime, float distanceTime, BotOwner botOwner, StringBuilder stringBuilder)
    {
        float accuracySpeed = botOwner.Settings.Current.CurrentAccuratySpeed;
        stringBuilder?.AppendLine($"accuracySpeed [{accuracySpeed}]");

        float calculatedAimTime = angleTime * distanceTime * accuracySpeed;
        stringBuilder?.AppendLine($"calculatedAimTime [{calculatedAimTime}] (angleTime * distanceTime * accuracySpeed)");
        return calculatedAimTime;
    }

    private static float CalcCoverMod(
        float baseAimTime,
        BotOwner botOwner,
        BotComponent botComponent,
        BotSettingsComponents fileSettings,
        StringBuilder stringBuilder
    )
    {
        CoverPoint coverInUse = botComponent?.Cover.CoverInUse;
        bool inCover = botOwner.Memory.IsInCover || coverInUse?.BotInThisCover == true;
        if (inCover)
        {
            baseAimTime *= fileSettings.Aiming.COEF_FROM_COVER;
            stringBuilder?.AppendLine($"In Cover: [{baseAimTime}] : COEF_FROM_COVER [{fileSettings.Aiming.COEF_FROM_COVER}]");
        }
        return baseAimTime;
    }

    private static float CalcCurveOutput(
        AnimationCurve aimCurve,
        float input,
        float modifier,
        StringBuilder stringBuilder,
        string curveType
    )
    {
        float result = aimCurve.Evaluate(input);
        result *= modifier;
        stringBuilder?.AppendLine($"{curveType} Curve Output [{result}] : input [{input}] : Multiplier: [{modifier}]");
        return result;
    }

    private static float CalcMoveModifier(
        bool moving,
        float timeToAimResult,
        BotSettingsComponents fileSettings,
        StringBuilder stringBuilder
    )
    {
        if (moving)
        {
            timeToAimResult *= fileSettings.Aiming.COEF_IF_MOVE;
            stringBuilder?.AppendLine($"Moving [{timeToAimResult}] : Moving Coef [{fileSettings.Aiming.COEF_IF_MOVE}]");
        }
        return timeToAimResult;
    }

    private static float CalcADSModifier(bool aiming, float timeToAimResult, StringBuilder stringBuilder)
    {
        if (aiming)
        {
            float adsMulti = SAINPlugin.LoadedPreset.GlobalSettings.Aiming.AimDownSightsAimTimeMultiplier;
            timeToAimResult *= adsMulti;
            stringBuilder?.AppendLine($"Aiming Down Sights [{timeToAimResult}] : ADS Multiplier [{adsMulti}]");
        }
        return timeToAimResult;
    }

    private static float ClampAimTime(float timeToAimResult, BotSettingsComponents fileSettings, StringBuilder stringBuilder)
    {
        float minAimTime = SAINPlugin.LoadedPreset.GlobalSettings.Aiming.MinAimTime;
        float maxAimTime = fileSettings.Aiming.MAX_AIM_TIME;
        float clampedResult = Mathf.Clamp(timeToAimResult, minAimTime, maxAimTime);
        if (clampedResult != timeToAimResult)
        {
            stringBuilder?.AppendLine($"Clamped Aim Time [{clampedResult}] : MIN_AIM_TIME: {minAimTime} MAX_AIM_TIME [{maxAimTime}]");
        }
        return clampedResult;
    }

    private static float CalcPanic(bool panicing, float calculatedAimTime, BotSettingsComponents fileSettings, StringBuilder stringBuilder)
    {
        if (panicing)
        {
            calculatedAimTime *= fileSettings.Aiming.PANIC_COEF;
            stringBuilder?.AppendLine($"Panicing [{calculatedAimTime}] : Panic Coef [{fileSettings.Aiming.PANIC_COEF}]");
        }
        return calculatedAimTime;
    }

    private static float CalcFasterCQB(float distance, float aimTimeResult, SAINAimingSettings aimSettings, StringBuilder stringBuilder)
    {
        if (!SAINPlugin.LoadedPreset.GlobalSettings.Aiming.FasterCQBReactionsGlobal)
        {
            return aimTimeResult;
        }
        if (aimSettings?.FasterCQBReactions == true && distance <= aimSettings.FasterCQBReactionsDistance)
        {
            float ratio = distance / aimSettings.FasterCQBReactionsDistance;
            float fasterTime = aimTimeResult * ratio;
            fasterTime = Mathf.Clamp(fasterTime, aimSettings.FasterCQBReactionsMinimum, aimTimeResult);
            stringBuilder?.AppendLine(
                $"Faster CQB Aim Time: Result [{fasterTime}] : Original [{aimTimeResult}] : At Distance [{distance}] with maxDist [{aimSettings.FasterCQBReactionsDistance}]"
            );
            return fasterTime;
        }
        return aimTimeResult;
    }

    private static float CalcAttachmentMod(BotComponent bot, float aimTimeResult, StringBuilder stringBuilder)
    {
        Enemy enemy = bot?.GoalEnemy;
        if (enemy != null)
        {
            float modifier = enemy.Aim.AimAndScatterMultiplier;
            stringBuilder?.AppendLine(
                $"Bot Attachment Mod: Result [{aimTimeResult / modifier}] : Original [{aimTimeResult}] : Modifier [{modifier}]"
            );
            aimTimeResult /= modifier;
        }
        return aimTimeResult;
    }
}

public class SmoothTurnPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotSteering), nameof(BotSteering.Steering));
    }

    [PatchPrefix]
    public static bool Patch(BotSteering __instance)
    {
        BotOwner botOwner = __instance._owner;
        if (GameWorldComponent.TryGetPlayerComponent(botOwner, out PlayerComponent playerComponent) && playerComponent.BotComponent != null)
        {
            if (playerComponent.BotComponent.SAINLayersActive)
            {
                var controller = playerComponent.CharacterController;
                controller.UpdateTurnSettings(
                    Time.deltaTime,
                    botOwner,
                    playerComponent.BotComponent,
                    GlobalSettingsClass.Instance.Steering.RANDOMSWAY_TOGGLE
                );
                controller.UpdateBotTurnData(Time.deltaTime);
                controller.RotatePlayer(playerComponent);
                __instance._lookDirection = playerComponent.CharacterController.TurnData.CurrentLookDirection;
                return false;
            }
            var turnData = playerComponent.CharacterController.TurnData;
            var steeringDir = __instance._lookDirection;
            turnData.CurrentLookDirection = steeringDir;
            turnData.NewTargetLookDirection = steeringDir;
            turnData.LastTargetLookDirection = steeringDir;
            playerComponent.CharacterController.TurnData = turnData;
        }
        return true;
    }
}

public class BotSteeringPitchLimitPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotSteering), nameof(BotSteering.SetYAngle));
    }

    [PatchPrefix]
    public static void Patch(ref float angle)
    {
        angle = Mathf.Max(angle, -65f); // Prevents bots from looking too far down
    }
}
