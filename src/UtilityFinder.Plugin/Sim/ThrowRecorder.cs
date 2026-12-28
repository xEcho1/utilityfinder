using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using UtilityFinder.Model;
using UtilityFinder.Util;

namespace UtilityFinder.Sim;

/// <summary>
/// Records every real throw (player state at release + the grenade's actual launch) together with what the
/// hard-coded launch formula predicted. The formula was pinned from these recordings; from now on they are a guard
/// that shows when a CS2 update changes throwing (errors above ~1 u/s).
/// Written as one JSON object per line to data/throws.jsonl.
/// </summary>
public sealed class ThrowRecorder(string file)
{
    public sealed record Entry(
        DateTime Time, string Map, string Nade,
        V Feet, V Eye, float Pitch, float Yaw, float Strength, V PlayerVel, bool OnGround, bool Ducking, float EyeAboveFloor,
        V ActualPos, V ActualVel, V PredictedPos, V PredictedVel, float PosError, float VelError,
        float SinceJumpPoint = float.NaN);

    private static readonly JsonSerializerOptions Json = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals }; // NaN: thrown from the ground

    public int Count { get; private set; } = CountLines(file);

    /// <summary>Recent velocity errors (u/s), for the "throw model check" status.</summary>
    public readonly Queue<float> RecentVelErrors = new();

    public Entry Record(string map, UserThrow t, ThrowModel model, float eyeAboveFloor)
    {
        var s = t.Snap;
        var (pp, pv) = model.Predict(s.Eye, s.Pitch, s.Yaw, s.Strength, s.Velocity, s.OnGround, s.Ducking, s.History);
        var e = new Entry(DateTime.UtcNow, map, t.Nade.ToString(),
            s.Feet, s.Eye, s.Pitch, s.Yaw, s.Strength, s.Velocity, s.OnGround, s.Ducking, eyeAboveFloor,
            t.StartPos, t.StartVel, pp, pv, Vector3.Distance(pp, t.StartPos), Vector3.Distance(pv, t.StartVel),
            SinceJumpPoint(s));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.AppendAllText(file, JsonSerializer.Serialize(e, Json) + "\n");
            Count++;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* recording is best effort */ }
        RecentVelErrors.Enqueue(e.VelError);
        while (RecentVelErrors.Count > 20) RecentVelErrors.Dequeue();
        return e;
    }

    /// <summary>Seconds since the jumpthrow point for a throw released while rising (NaN otherwise).</summary>
    public static float SinceJumpPoint(PlayerSnap s)
    {
        float vt = s.Ducking ? ThrowModel.JumpThrowVzDucking : ThrowModel.JumpThrowVz;
        return !s.OnGround && s.Velocity.Z > 0 && s.Velocity.Z < vt ? (vt - s.Velocity.Z) / ThrowModel.Gravity : float.NaN;
    }

    private static int CountLines(string f)
    {
        try { return File.Exists(f) ? File.ReadLines(f).Count() : 0; }
        catch (IOException) { return 0; }
    }
}
