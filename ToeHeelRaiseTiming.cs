using UnityEngine;

/// <summary>
/// Timing of the standing "Toe & Heel Raises" exercise (Animator state Standing_CalfRaises), shared by the clip
/// generator and the runtime (PoseMatcher, UserAvatarIK). One 7.5s loop: rise onto the toes (1s), hold (1s), lower (1s),
/// pause, rock back onto the heels lifting the toes (1s), hold (1s), lower (1s), pause. Six loops fill the 45s step.
/// </summary>
public static class ToeHeelRaiseTiming
{
    public const string StateName = "Standing_CalfRaises";
    public const float LoopSeconds = 7.5f;

    // Foot Up-Down and Toes Up-Down muscle values of the three foot poses (checked against the avatar rig). The other
    // standing clips keep Foot Up-Down at 0, which leaves this rig's heels a few cm off the floor, so the exercise uses
    // feet flat on the floor as its rest pose.
    // Flat: whole sole on the floor. Toes: heels about 9cm up, balls and toes on the floor (head about 7cm higher).
    // Heels: front of the feet about 8cm up, heels on the floor (head about 1cm lower).
    public const float FlatFoot = -0.35f, FlatToes = 0.30f;
    public const float ToeRaiseFoot = 0.40f, ToeRaiseToes = -0.20f;
    public const float HeelRaiseFoot = -0.95f, HeelRaiseToes = 0.10f;

    public const float ToeUpStart = 0.25f, ToeUpEnd = 1.25f, ToeDownStart = 2.25f, ToeDownEnd = 3.25f;
    public const float HeelUpStart = 3.75f, HeelUpEnd = 4.75f, HeelDownStart = 5.75f, HeelDownEnd = 6.75f;

    /// <summary>How far onto the toes the instructor is at time t of the loop (0 = feet flat, 1 = top of the raise).</summary>
    public static float ToeAmount(float t) => Phase(Wrap(t), ToeUpStart, ToeUpEnd, ToeDownStart, ToeDownEnd);

    /// <summary>How far back onto the heels (toes lifted) the instructor is at time t of the loop (0 = flat, 1 = full).</summary>
    public static float HeelAmount(float t) => Phase(Wrap(t), HeelUpStart, HeelUpEnd, HeelDownStart, HeelDownEnd);

    /// <summary>
    /// True when time t of the loop is nearer the toe raise than the heel raise (the pauses are split in the middle),
    /// i.e. the raise the instructor is doing or about to do.
    /// </summary>
    public static bool IsNearerToeRaise(float t)
    {
        t = Wrap(t);
        float afterToe = 0.5f * (ToeDownEnd + HeelUpStart);                  // middle of the pause after the toe raise (3.5s)
        float afterHeel = 0.5f * (HeelDownEnd + LoopSeconds + ToeUpStart);    // middle of the pause after the heel raise (7.25s)
        return t < afterToe || t >= afterHeel;
    }

    static float Wrap(float t) => Mathf.Repeat(t, LoopSeconds);

    static float Phase(float t, float upStart, float upEnd, float downStart, float downEnd)
    {
        if (t <= upStart || t >= downEnd) return 0f;
        if (t < upEnd) return Mathf.SmoothStep(0f, 1f, (t - upStart) / (upEnd - upStart));
        if (t <= downStart) return 1f;
        return Mathf.SmoothStep(1f, 0f, (t - downStart) / (downEnd - downStart));
    }
}
