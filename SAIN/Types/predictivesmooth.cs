using UnityEngine;

namespace SAIN.Types.TurnSmoothing;

public struct BotTurnData(Vector3 lookDir)
{
    public Vector3 CurrentLookDirection = lookDir;
    public Vector3 NewTargetLookDirection = lookDir;
    public Vector3 LastTargetLookDirection = lookDir;
    public Vector3 TargetVelocity = Vector3.zero;
    public float TargetVelocityMagnitude = 0f;

    /// <summary>Current turn speed of the head, degrees per second (the inertia state).</summary>
    public float AngularSpeed = 0f;

    public Vector3 RandomSwayOffset = Vector3.zero;

    public SmoothTurnConfig Config = new(
        0.06f,
        300f,
        SAINPlugin.LoadedPreset.GlobalSettings.Steering.ConvergenceBoost,
        SAINPlugin.LoadedPreset.GlobalSettings.Steering.MIN_STEERING_PITCH
    );
}

public struct SmoothTurnConfig(float smoothingFactor, float turnSpeedCap, float convergenceBoost, float minPitch, float turnAcceleration = 0f)
{
    public float SmoothingFactor = smoothingFactor;
    public float MaxAngularVelocity = turnSpeedCap;
    public float ConvergenceBoost = convergenceBoost;
    public float MinPitch = minPitch;
    public float TurnAcceleration = turnAcceleration;
}

public static class PredictiveLookSmoothing
{
    /// <summary>
    /// Updates the smoothed look direction towards the target with predictive compensation.
    /// </summary>
    public static BotTurnData UpdateSmoothedDirection(BotTurnData turnData, float deltaTime)
    {
        if (deltaTime <= 0f)
        {
            return turnData;
        }

        // Calculate target angular velocity
        turnData = UpdateTargetVelocity(turnData, deltaTime);
        turnData = StepTurn(turnData, deltaTime);

        return turnData;
    }

    private static BotTurnData UpdateTargetVelocity(BotTurnData turnData, float deltaTime)
    {
        if (turnData.NewTargetLookDirection == Vector3.zero)
        {
            turnData.NewTargetLookDirection = Vector3.forward; // Default to forward if no direction is set
        }

        turnData.NewTargetLookDirection.Normalize();

        // Calculate angular velocity using cross product and dot product
        var cross = Vector3.Cross(turnData.LastTargetLookDirection, turnData.NewTargetLookDirection);
        var dot = Vector3.Dot(turnData.LastTargetLookDirection, turnData.NewTargetLookDirection);

        // Calculate angular velocity in degrees per second
        var angularChange = Mathf.Atan2(cross.magnitude, dot) * Mathf.Rad2Deg;
        var angularVelocityVector = cross.magnitude > 0.001f ? cross.normalized * (angularChange / deltaTime) : Vector3.zero;

        // Smooth the velocity estimate to reduce noise
        var velocitySmoothingFactor = Mathf.Clamp01(deltaTime * 10f);
        turnData.TargetVelocity = Vector3.Lerp(turnData.TargetVelocity, angularVelocityVector, velocitySmoothingFactor);
        turnData.TargetVelocityMagnitude = turnData.TargetVelocity.magnitude;

        // Clamp to maximum angular velocity
        if (turnData.TargetVelocityMagnitude > turnData.Config.MaxAngularVelocity)
        {
            turnData.TargetVelocity = turnData.TargetVelocity.normalized * turnData.Config.MaxAngularVelocity;
        }

        turnData.LastTargetLookDirection = turnData.NewTargetLookDirection;
        return turnData;
    }

    private const float DEFAULT_TURN_ACCELERATION = 1500f;
    private const float CONVERGENCE_THRESHOLD = 45f;
    private const float MAX_STEP_TIME = 0.1f; // a frame hitch must not become a snap

    /// <summary>
    /// Turns the look direction towards the target with inertia: the head has a turn speed that is capped
    /// (MaxAngularVelocity), changes only at a limited rate (TurnAcceleration), and brakes early enough to
    /// stop on the target. The old per-frame Slerp factor is kept as a time constant: close to the target
    /// the turn speed is at most angle / tau, so tracking feels like before, but the start and the end are no longer instant.
    /// </summary>
    private static BotTurnData StepTurn(BotTurnData turnData, float deltaTime)
    {
        SmoothTurnConfig config = turnData.Config;
        float dt = Mathf.Min(deltaTime, MAX_STEP_TIME);
        Vector3 current = turnData.CurrentLookDirection;
        Vector3 target = turnData.LastTargetLookDirection;

        float angle = Vector3.Angle(current, target);
        float accel = config.TurnAcceleration > 0f ? config.TurnAcceleration : DEFAULT_TURN_ACCELERATION;

        float maxSpeed = config.MaxAngularVelocity;
        if (angle > CONVERGENCE_THRESHOLD)
        {
            maxSpeed *= Mathf.Lerp(1f, config.ConvergenceBoost, (angle - CONVERGENCE_THRESHOLD) / (180f - CONVERGENCE_THRESHOLD));
        }

        float tau = SmoothingToTimeConstant(config.SmoothingFactor);
        float desiredSpeed = Mathf.Min(maxSpeed, angle / tau);
        desiredSpeed = Mathf.Min(desiredSpeed, Mathf.Sqrt(2f * accel * angle)); // brake in time, no overshoot

        float speed = Mathf.MoveTowards(turnData.AngularSpeed, desiredSpeed, accel * dt);
        float step = Mathf.Min(speed * dt, angle);
        turnData.AngularSpeed = speed;

        Vector3 next = angle > 0.0001f ? Vector3.RotateTowards(current, target, step * Mathf.Deg2Rad, 0f) : target;
        turnData.CurrentLookDirection = ClampPitch(next, config.MinPitch);
        return turnData;
    }

    /// <summary>Converts the old per-frame (60 fps) Slerp factor into a time constant in seconds.</summary>
    private static float SmoothingToTimeConstant(float smoothingFactor)
    {
        float s = Mathf.Clamp(smoothingFactor, 0.001f, 0.999f);
        return -(1f / 60f) / Mathf.Log(1f - s);
    }

    private static Vector3 ClampPitch(Vector3 direction, float minPitch)
    {
        if (direction.sqrMagnitude < 0.0001f)
        {
            return Vector3.forward;
        }
        Quaternion rotation = Quaternion.LookRotation(direction, Vector3.up);
        Vector3 euler = rotation.eulerAngles;
        float pitch = euler.x;
        if (pitch > 180f)
        {
            pitch -= 360f;
        }
        if (pitch >= minPitch)
        {
            return direction.normalized;
        }
        return Quaternion.Euler(minPitch, euler.y, euler.z) * Vector3.forward;
    }
}
