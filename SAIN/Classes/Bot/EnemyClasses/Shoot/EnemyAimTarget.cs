using System.Collections.Generic;
using EFT;
using EFT.Ballistics;
using SAIN.Helpers;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings.Categories;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.EnemyClasses;

public class EnemyAimTarget(EnemyData enemyData) : EnemyBase(enemyData, enemyData.Enemy.Bot)
{
    private static readonly EAimTargetPart[] _parts =
    [
        EAimTargetPart.Head,
        EAimTargetPart.Chest,
        EAimTargetPart.Stomach,
        EAimTargetPart.LeftArm,
        EAimTargetPart.RightArm,
        EAimTargetPart.LeftLeg,
        EAimTargetPart.RightLeg,
    ];

    private readonly float[] _weights = new float[_parts.Length];

    private EAimTargetPart? _chosen;
    private bool _headDeclined;
    private float _repickTime;
    private float _scatterRollTime = -999f;
    private Vector2 _scatterDisc;

    public EAimTargetPart? ChosenPart
    {
        get { return _chosen; }
    }

    private static AimTargetSettings Settings
    {
        get { return SAINPlugin.LoadedPreset.GlobalSettings.Aiming.AimTarget; }
    }
    
    public Vector3? GetPointToShoot(bool allowRepick = true)
    {
        if (!Settings.Enabled)
        {
            return null;
        }

        float distance = Enemy.RealDistance;
        if (distance < Settings.CloseRangeTorsoDistance)
        {
            _chosen = null;
            _headDeclined = false;
            Vector3? torso = TorsoPoint();
            if (torso == null && Settings.HeadOnlyScatterRadius > 0f && OnlyHeadCanBeShot())
            {
                // Only the head is shootable up close: it stays the aim point, with the head-only scatter (see HeadScatter).
                _headDeclined = true;
                return Enemy.Vision.EnemyParts.Parts[EBodyPart.Head].ShootPoint;
            }
            return torso;
        }

        var parts = Enemy.Vision.EnemyParts;
        // A head pick that the head rules declined stops at once when more than the head becomes shootable (the bot then aims normally).
        bool headDeclinedOver = _headDeclined && !OnlyHeadCanBeShot();
        if (_chosen == null || _repickTime < Time.time || !CanShoot(_chosen.Value) || headDeclinedOver)
        {
            if (!allowRepick)
            {
                return null;
            }

            _chosen = Pick(distance);
            _headDeclined = false;
            if (_chosen == null && Settings.HeadOnlyScatterRadius > 0f && OnlyHeadCanBeShot())
            {
                // Only the head peeks out and the head rules (aim for head, chance, weights) did not pick it: the head stays the aim point, with the head-only scatter.
                _chosen = EAimTargetPart.Head;
                _headDeclined = true;
            }
            _repickTime = Time.time + Random.Range(Settings.RepickTimeMin, Settings.RepickTimeMax);
        }

        if (_chosen == null)
        {
            return null;
        }

        var part = parts.Parts[_chosen.Value.ToBodyPart()];
        Vector3? point = part.ShootPoint;
        if (point == null)
        {
            return null;
        }

        float spread = Settings.AimPointSpread;
        if (spread >= 1f)
        {
            return point;
        }

        return Vector3.Lerp(part.Transform.position, point.Value, spread);
    }

    private EAimTargetPart? Pick(float distance)
    {
        AimTargetWeights weights = BotWeights();
        float limbScale = LimbScale(distance);
        bool canHead = Bot.Info.FileSettings.Aiming.AimForHead && EFTMath.RandomBool(Bot.Info.FileSettings.Aiming.AimForHeadChance);

        float total = 0f;
        for (int i = 0; i < _parts.Length; i++)
        {
            EAimTargetPart part = _parts[i];
            float weight = 0f;

            if (CanShoot(part) && (canHead || part != EAimTargetPart.Head))
            {
                weight = weights.For(part);
                if (IsSmallTarget(part))
                {
                    weight *= limbScale;
                }
            }

            _weights[i] = weight;
            total += weight;
        }

        if (total <= 0f)
        {
            return PickNonHeadFallback(weights);
        }

        float roll = Random.Range(0f, total);
        EAimTargetPart? last = null;
        for (int i = 0; i < _parts.Length; i++)
        {
            if (_weights[i] <= 0f)
            {
                continue;
            }
            last = _parts[i];
            roll -= _weights[i];
            if (roll <= 0f)
            {
                return _parts[i];
            }
        }
        return last;
    }

    /// <summary>
    /// Fork: nothing was picked (typically the head has weight 0 and the arms and legs are beyond the distance falloff). The head is never taken while any other part can be shot:
    /// pick among those parts by their raw weights (no falloff, at least a small weight each). Null when only the head, or nothing, can be shot.
    /// </summary>
    private EAimTargetPart? PickNonHeadFallback(AimTargetWeights weights)
    {
        float total = 0f;
        for (int i = 0; i < _parts.Length; i++)
        {
            EAimTargetPart part = _parts[i];
            float weight = 0f;
            if (part != EAimTargetPart.Head && CanShoot(part))
            {
                weight = Mathf.Max(weights.For(part), 0.01f);
            }
            _weights[i] = weight;
            total += weight;
        }

        if (total <= 0f)
        {
            return null;
        }

        float roll = Random.Range(0f, total);
        EAimTargetPart? last = null;
        for (int i = 0; i < _parts.Length; i++)
        {
            if (_weights[i] <= 0f)
            {
                continue;
            }
            last = _parts[i];
            roll -= _weights[i];
            if (roll <= 0f)
            {
                return _parts[i];
            }
        }
        return last;
    }

    private AimTargetWeights BotWeights()
    {
        var botSettings = Bot.Info.FileSettings.Aiming;
        return botSettings.OverrideAimTargetWeights ? botSettings.AimTargetWeights : Settings.Weights;
    }

    private static float LimbScale(float distance)
    {
        float start = Settings.LimbFalloffStart;
        float end = Settings.LimbFalloffEnd;
        if (distance <= start)
        {
            return 1f;
        }
        if (distance >= end || end <= start)
        {
            return 0f;
        }
        return 1f - ((distance - start) / (end - start));
    }

    private static bool IsSmallTarget(EAimTargetPart part)
    {
        return part != EAimTargetPart.Chest && part != EAimTargetPart.Stomach;
    }

    private bool CanShoot(EAimTargetPart part)
    {
        return Enemy.Vision.EnemyParts.Parts.TryGetValue(part.ToBodyPart(), out var data) && data.CanShoot;
    }

    /// <summary>
    /// Diagnostic: one line per hit this bot lands on the human player (AimAtPlayerLog setting): body part, damage, how long the bot had seen the player, what it was aiming at,
    /// and the frame number (several lines with the same frame = several damage events in one frame).
    /// </summary>
    private int _shotsAtPlayer;
    private int _hitsOnPlayer;

    /// <summary>Diagnostic: one shot fired by this bot while the human player is its goal enemy (called from Recoil.WeaponShot).</summary>
    public void CountShot()
    {
        _shotsAtPlayer++;
    }

    /// <summary>Diagnostic: what the vanilla aim is doing right now: spread, time coefficient, held offset, SAIN's recoil kick.</summary>
    private string AimInternals()
    {
        var bot = Enemy.Bot;
        var recoil = bot.Info.WeaponInfo.Recoil.CurrentAngles;
        if (bot.BotOwner.AimingManager?.CurrentAiming is not BotAimingData aim)
        {
            return $"recoil kick {recoil.x:0.00}/{recoil.y:0.00} deg (vert/horiz), aim data n/a";
        }
        Vector3 off = aim._offsetStandart;
        float coef = aim._timeCoef;
        return $"close weapon {bot.BotOwner.WeaponManager.IsCloseWeapon}, spread {aim.LastSpreadCount:0.00} m x time coef {coef:0.00} = {aim.LastSpreadCount * coef:0.00} m, "
            + $"held offset {off.x * coef:0.00}/{off.y * coef:0.00}/{off.z * coef:0.00} m (x/y/z, after time coef), scattering coef {bot.BotOwner.Settings.Current.CurrentScattering:0.000}/{bot.BotOwner.Settings.Current.CurrentScatteringClose:0.000} per m (far/close), "
            + $"recoil kick {recoil.x:0.00}/{recoil.y:0.00} deg (vert/horiz)";
    }

    public void LogHit(DamageInfo damage, EBodyPart bodyPart)
    {
        if (!SAINPlugin.LoadedPreset.GlobalSettings.Fork.AimAtPlayerLog || Enemy.EnemyPlayer?.IsYourPlayer != true)
        {
            return;
        }
        var bot = Enemy.Bot;
        _hitsOnPlayer++;
        float now = Time.time;
        var vision = Enemy.Vision;
        var status = Enemy.Status;
        string seen = vision.Seen
            ? $"first seen {now - vision.TimeFirstSeen:0.00} s ago, in view for {now - vision.VisibleStartTime:0.00} s, last seen {vision.TimeSinceSeen:0.00} s ago"
            : "never seen";
        string firstShot = status.TimeFirstShotAtMe >= 0f ? $"{now - status.TimeFirstShotAtMe:0.00} s" : "no";
        Logger.LogInfoAlways(
            $"[HitLog] t={now:0.00} frame={Time.frameCount} {bot.name} [{bot.Info.Profile.WildSpawnType}] hit you in the {bodyPart}: damage {damage.Damage:0.0} ({damage.DamageType}), "
                + $"armor damage {damage.ArmorDamage:0.0}, overdamage from {(damage.OverDamageFrom.HasValue ? damage.OverDamageFrom.Value.ToString() : "none")}, dist {Enemy.RealDistance:0.0} m, "
                + $"{seen}, bot shot at you for {firstShot}, aim part {(_chosen.HasValue ? _chosen.Value.ToString() : "none")}, head only {OnlyHeadCanBeShot()}, "
                + $"fire mode {bot.Info.WeaponInfo.SelectedFireMode}, weapon {damage.Weapon?.TemplateId}, your pose {Enemy.EnemyPlayer.Pose}, bot decision {bot.Decision.CurrentCombatDecision}, "
                + $"shots fired at you so far {_shotsAtPlayer}, hits {_hitsOnPlayer}, {AimInternals()}"
        );
    }

    private static readonly Dictionary<int, float> _aimLogTimes = [];

    /// <summary>Diagnostic: while this bot shoots at the player, one line (at most every 1.5 s) saying where it aims and why (see the AimAtPlayerLog setting).</summary>
    public void LogAim(SAIN.Components.BotComponent bot, Vector3 endPoint, Vector3 realPoint, Vector3 scatter)
    {
        if (!SAINPlugin.LoadedPreset.GlobalSettings.Fork.AimAtPlayerLog || Enemy.EnemyPlayer?.IsYourPlayer != true || bot.BotOwner.ShootData?.Shooting != true)
        {
            return;
        }
        int id = bot.BotOwner.Id;
        if (_aimLogTimes.TryGetValue(id, out float last) && Time.time - last < 1.5f)
        {
            return;
        }
        _aimLogTimes[id] = Time.time;
        float feet = Enemy.EnemyPlayer.Position.y;
        var weapon = bot.Info.WeaponInfo;
        Logger.LogInfoAlways(
            $"[AimLog] t={Time.time:0.0} {bot.name} [{bot.Info.Profile.WildSpawnType}] shoots at you: dist {Enemy.RealDistance:0} m, aim height {endPoint.y - feet:0.00} m above your feet "
                + $"(real target {realPoint.y - feet:0.00}), chosen part {(_chosen.HasValue ? _chosen.Value.ToString() : "none")}, head peek (head and arms only) {OnlyHeadCanBeShot()}, head declined {_headDeclined}, "
                + $"head-only scatter {scatter.magnitude:0.00} m (not the bot's general aim error), optic {bot.PlayerComponent.Equipment.CurrentWeaponInfo?.HasOptic}, fire mode {weapon.SelectedFireMode}, your pose {Enemy.EnemyPlayer.Pose}, "
                + $"shots fired at you so far {_shotsAtPlayer}, hits {_hitsOnPlayer}, {AimInternals()}"
        );
    }

    /// <summary>True while only the head can be shot and the head-only scatter is on: the vanilla "aim for head" roll must not give a clean head aim then.</summary>
    public bool HeadOnlyTarget
    {
        get { return Settings.HeadOnlyScatterRadius > 0f && OnlyHeadCanBeShot(); }
    }

    private bool OnlyHeadCanBeShot()
    {
        var parts = Enemy.Vision.EnemyParts.Parts;
        if (!parts.TryGetValue(EBodyPart.Head, out var head) || !head.CanShoot)
        {
            return false;
        }
        foreach (var pair in parts)
        {
            // Head peek: the head is shootable and nothing but arms besides it. A shootable chest, stomach or leg ends it.
            if (pair.Key != EBodyPart.Head && pair.Key != EBodyPart.LeftArm && pair.Key != EBodyPart.RightArm && pair.Value.CanShoot)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Extra aim error, always, while the head is shootable and nothing else but the arms is (head alone, or head with an arm or both arms showing): a random offset in a disc (meters) perpendicular to the line of sight,
    /// re-rolled every 0.3 s so each burst or tap is independent. Zero when the debuff does not apply. Mostly misses the head (it lands on the cover or past it).
    /// </summary>
    public Vector3 HeadScatter(Vector3 aimPoint, Vector3 origin)
    {
        float radius = Settings.HeadOnlyScatterRadius;
        // Forced: no dependence on the head rules or the bot type (Goons and Santa roll AimForHead); only "head is the only shootable part" counts.
        if (radius <= 0f || !OnlyHeadCanBeShot())
        {
            return Vector3.zero;
        }
        if (Time.time - _scatterRollTime > 0.3f)
        {
            _scatterRollTime = Time.time;
            _scatterDisc = Random.insideUnitCircle * radius;
        }
        Vector3 direction = aimPoint - origin;
        if (direction.sqrMagnitude < 0.01f)
        {
            return Vector3.zero;
        }
        direction.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, direction);
        if (right.sqrMagnitude < 0.0001f)
        {
            return Vector3.zero;
        }
        right.Normalize();
        Vector3 up = Vector3.Cross(direction, right);
        return right * _scatterDisc.x + up * _scatterDisc.y;
    }

    private Vector3? TorsoPoint()
    {
        var parts = Enemy.Vision.EnemyParts.Parts;
        return parts[EBodyPart.Chest].ShootPoint ?? parts[EBodyPart.Stomach].ShootPoint;
    }
}
