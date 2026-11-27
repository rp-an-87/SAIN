using EFT;
using SAIN.Components;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.EnemyClasses;

public class EnemyVisionDistanceClass : EnemyBase
{
    public EnemyVisionDistanceClass(EnemyData enemyData)
        : base(enemyData, enemyData.Enemy.Bot) { }

    public float Value
    {
        get
        {
            if (_nextCalcTime < Time.time)
            {
                _nextCalcTime = Time.time + _calcFreq;
                _visionDist = CalcVisionDistance();
            }
            return _visionDist;
        }
    }

    private bool IsEnemyAlwaysInVisibleDistance()
    {
        if (
            Enemy.Vision.Angles.AngleToEnemy < 30f
            && Enemy.KnownPlaces.EnemyDistanceFromLastKnown < 3
            && BotManagerComponent.Instance.TimeVision.VisibilityRatio > 0.5f
        )
        {
            // Fork: dense fog (Season Rotator compat) cancels this rule, otherwise a bot that already knows roughly where the player is sees through any fog.
            if (BotManagerComponent.Instance.WeatherVision.DenseFogFactor < 1f)
            {
                if (_nextFogLogTime < Time.time)
                {
                    _nextFogLogTime = Time.time + 10f;
                    Logger.LogInfoAlways(
                        $"[DenseFog] t={Time.time:0.0} {Bot.name}: always-visible rule skipped, fog factor {BotManagerComponent.Instance.WeatherVision.DenseFogFactor:0.00}"
                    );
                }
                return false;
            }
            return true;
        }
        return false;
    }

    private float CalcVisionDistance()
    {
        if (IsEnemyAlwaysInVisibleDistance())
        {
            return 1000f;
        }

        float angleMod = CalcAngleMod();

        float moveMod = CalcMovementMod();
        float gearMod = CalcGearStealthMod();
        float flareMod = GetFlare();

        SAINEnemyStatus status = Enemy.Status;
        bool posFlare = status.PositionalFlareEnabled;
        bool shotAtMe = status.ShotAtMeRecently;

        float positionalFlareMod = posFlare ? 1.5f : 1f;
        // Fork: with shot reaction on for this bot, being shot at gives a smaller (configurable) vision distance bonus.
        float underFireMulti = Enemy.Bot.ShotReaction.Enabled ? SAINPlugin.LoadedPreset.GlobalSettings.Fork.ShotUnderFireVisionMulti : 1.5f;
        float underFire = shotAtMe ? underFireMulti : 1f;
        float finalModifier = (moveMod * angleMod * flareMod * positionalFlareMod * underFire) / gearMod;

        float defaultVisDist = BotOwner.LookSensor.VisibleDist;
        float result = (defaultVisDist * finalModifier) - defaultVisDist;

        // Fork: fog caps the total sight (base + bonuses) against this enemy at K / fog meters, about what the player sees. Thermal sights keep their range.
        var weather = BotManagerComponent.Instance.WeatherVision;
        var timeSettings = SAINPlugin.LoadedPreset.GlobalSettings.Look.Time;
        if (timeSettings.DenseFogEnabled && weather.CurveFog > 0.0001f && Bot.PlayerComponent.Equipment.CurrentWeaponInfo?.HasThermalSight != true)
        {
            float total = defaultVisDist + result;
            float cap = Mathf.Max(timeSettings.DenseFogVisibilityK / weather.CurveFog, timeSettings.DenseFogMinDistance);
            if (total > cap)
            {
                if (_nextCapLogTime < Time.time)
                {
                    _nextCapLogTime = Time.time + 10f;
                    Logger.LogInfoAlways(
                        $"[DenseFog] t={Time.time:0.0} {Bot.name}: sight capped {total:0} -> {cap:0} m (base {defaultVisDist:0} m, bonus x{finalModifier:0.00}, fog {weather.CurveFog:0.0000}, enemy at {Enemy.RealDistance:0} m)"
                    );
                }
                result = cap - defaultVisDist;
            }
        }

        // if (EnemyPlayer.IsYourPlayer &&
        //     _nextLogTime < Time.time)
        // {
        //     _nextLogTime = Time.time + 0.5f;
        //     Logger.LogWarning($"Result: [{result}] : Final Mod: {finalModifier} : defaultVisDist {defaultVisDist} : sprint {sprint} : gear {gear} : angle {angle} : flareMod {flareMod} : positionalFlareMod {positionalFlareMod} : underFire {underFire} : aiReduction {aiReduction} ");
        // }

        return result;
    }

    private float CalcMovementMod()
    {
        float velocity = Enemy.Vision.EnemyVelocity;
        float result = Mathf.Lerp(0.9f, _sprintMod, velocity);

        // if (EnemyPlayer.IsYourPlayer &&
        //     _nextLogTime < Time.time)
        // {
        //     Logger.LogWarning($"Velocity: [{velocity}] : Vision Distance mod: {result}");
        // }

        return result;
    }

    private static float _sprintMod
    {
        get { return SAINPlugin.LoadedPreset.GlobalSettings.Look.VisionDistance.MovementDistanceModifier; }
    }

    private float CalcAngleMod()
    {
        // Reduce Bot Periph Vision
        float angleToEnemy = Enemy.Vision.Angles.AngleToEnemy;
        float maxAngle = Enemy.Vision.Angles.MaxVisionAngle;
        if (angleToEnemy > maxAngle)
        {
            return 0f;
        }

        float minAngle = 15f;
        if (angleToEnemy <= minAngle)
        {
            if (Bot.PlayerComponent.Equipment.CurrentWeaponInfo?.HasOptic == true)
            {
                return 3f;
            }
            return 1.5f;
        }
        if (Enemy.RealDistance < 10f)
        {
            return 1f;
        }

        float num = maxAngle - minAngle;
        float num2 = angleToEnemy - minAngle;
        float ratio = 1f - num2 / num;
        float min = 0.25f;
        float max = 1.5f;
        float result = Mathf.InverseLerp(min, max, ratio);
        return result;
    }

    private float CalcGearStealthMod()
    {
        return Enemy.EnemyPlayerComponent.AIData.AIGearModifier.StealthModifier(Enemy.RealDistance);
    }

    private float GetFlare()
    {
        // if player shot a weapon recently
        // if player is using suppressed weapon, and has shot recently, don't increase vis distance as much.
        bool flareEnabled = EnemyPlayer.AIData.GetFlare;
        bool usingSuppressor = Enemy.EnemyPlayerComponent?.Equipment.CurrentWeaponInfo?.HasSuppressor == true;

        float flareMod;
        if (flareEnabled && !usingSuppressor)
        {
            flareMod = 1.25f;
        }
        else if (flareEnabled && usingSuppressor)
        {
            flareMod = 1.1f;
        }
        else
        {
            flareMod = 1f;
        }
        return flareMod;
    }

    private static float _nextFogLogTime;
    private static float _nextCapLogTime;
    private float _nextCalcTime;
    private float _calcFreq = 0.05f;
    private float _visionDist;
}
