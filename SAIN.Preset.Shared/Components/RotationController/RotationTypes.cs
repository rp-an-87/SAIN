using System.Runtime.Serialization;
using SAIN.Preset.Shared.Attributes;

namespace SAIN.Preset.Shared.Components.RotationController;

[DataContract]
public struct TurnSettings(float smoothingValue = 0.5f, float maxTurnSpeed = 360f, float turnAcceleration = 1500f)
{
    [DataMember]
    [MinMax(0f, 3f, 100f)]
    public float SmoothingValue = smoothingValue;

    [DataMember]
    [MinMax(0.01f, 1000f, 100f)]
    public float MaxTurnSpeed = maxTurnSpeed;

    /// <summary>
    /// How fast the turn speed itself can change (degrees per second, per second). Gives the head inertia:
    /// it ramps up and slows down before the target. 0 or less (key missing in an old preset) uses the built-in default.
    /// </summary>
    [DataMember]
    [MinMax(50f, 20000f, 1f)]
    public float TurnAcceleration = turnAcceleration;

    [DataMember]
    [Advanced]
    [Hidden]
    public EBotLookSmoothingMode SmoothingMode = EBotLookSmoothingMode.SmoothDamp;
}

public enum EBotLookMode
{
    Peace,
    Combat,
    CombatSprint,
    CombatVisibleEnemy,
    Aiming,
    RandomLook,
}

public enum EBotLookSmoothingMode
{
    Linear,
    SmoothDamp,
    SmoothDampAngle,
}
