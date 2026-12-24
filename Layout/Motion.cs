namespace HwMonitor;

/// <summary>
/// How things move. Every animation is driven by elapsed time, not by frame count, so it
/// takes the same time and looks the same whatever the frame rate.
/// </summary>
internal static class Motion
{
    /// <summary>Timer interval for a smooth ~60 frames a second.</summary>
    internal const int FrameMs = 15;

    /// <summary>Longest step an animation takes at once, so a pause never causes a jump.</summary>
    internal const float MaxStepSec = 0.05f;

    /// <summary>Glide time for live readings. New readings arrive once a second, so values are
    /// still gently moving when the next one lands instead of stopping and starting.</summary>
    internal const float GlideSec = 0.32f;

    private const double EaseSec = 0.166; // time constant of the standard ease

    /// <summary>Standard ease toward a target: quick at first, then settling.</summary>
    internal static double Ease(double current, double target, float dt) =>
        current + (target - current) * (1.0 - Math.Exp(-dt / EaseSec));

    /// <summary>Glides toward a target that keeps changing. Keeping the velocity between calls
    /// means a new target bends the movement rather than restarting it, with no overshoot.
    /// (Critically damped spring.)</summary>
    internal static float Glide(float current, float target, ref float velocity, float dt)
    {
        float omega = 2f / GlideSec;
        float x = omega * dt;
        float decay = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
        float offset = current - target;
        float temp = (velocity + omega * offset) * dt;
        velocity = (velocity - omega * temp) * decay;
        return target + (offset + temp) * decay;
    }
}
