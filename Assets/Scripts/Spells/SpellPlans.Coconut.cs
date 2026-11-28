using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Sizes and timings for the Coconut (a Botany pot). What's drawn and what the server does both read these: the
    /// coconut's radius is its model's (the user's Coconut prefab), so a hit is exactly where it's drawn.
    /// </summary>
    public static partial class SpellPlans
    {
        // ---------------------------------------------------------------- Coconut
        public const float CoconutGrow = 2f;                 // held out, the coconut grows in the pot (from a tenth of its size) this long...
        public const float CoconutSeed = 0.1f;
        public const float CoconutTilt = 0.25f;              // ...then the pot is turned forward, the coconut facing the aim...
        public const float CoconutEvery = 0.5f;              // ...and one shoots out, then another every this long...
        public const int CoconutShots = 4;                   // ...this many in all, a new one growing in the pot between
        public const float CoconutFirst = CoconutGrow + CoconutTilt;
        /// <summary>The last one's out: the pot's over (from the cast).</summary>
        public const float CoconutDone = CoconutFirst + (CoconutShots - 1) * CoconutEvery + 0.3f;

        public const float CoconutSpeed = 21f;               // out along the aim, falling...
        public const float CoconutLoft = 6f;                 // ...at what the centre dot is on, tipped up this many degrees (a steady lob)
        public const float CoconutAimReach = 25f;            // (aimed at nothing nearer: a point this far out along the view)
        public const float CoconutSpin = 14f;                // rad/s it spins end over end as it flies (about 2 turns a second)
        public const float CoconutScale = 1.5f;              // grown, the coconut is this many times its model's size (in the pot and flying)
        public const float CoconutSink = 0.55f;              // it sits down in the pot: lowered by this much of its (grown) height
        public const float CoconutGravity = 22f;             // (as everything else falls)
        public const float CoconutBounce = 0.45f;            // how much of its speed it bounces off with, then rolls
        public const float CoconutDamage = 8f;               // a direct hit (before it's touched anything): knocked back, ragdolled
        public const float CoconutKnock = 9f, CoconutKnockUp = 5f, CoconutRagdoll = 1.2f;
        public const float CoconutStepDamage = 5f;           // landed: stepping on it, ragdolled (it breaks)
        public const float CoconutStepRagdoll = 1f, CoconutStepUp = 3f;
        public const float CoconutLinger = 10f;              // landed, it lies about this long, then it's gone
        public const float CoconutFlyMax = 6f;               // never landed (off the map): gone after this
        public const float CoconutSmash = 0.4f;              // in flight, what it first hits is broken out this far round where it struck (m)
        public const float CoconutPopCone = 35f;             // a set-down pot: each pops out up to this many degrees off straight up (its up)...
        public const float CoconutPopSpeed = 0.75f;          // ...at this much of its shooting speed

        /// <summary>The coconut's radius (m): its model's, as it's drawn.</summary>
        public static float CoconutRadius
        {
            get
            {
                var b = PotModel.PlantBounds(PotCoconut);
                return Mathf.Max(0.08f, Mathf.Max(b.extents.x, Mathf.Max(b.extents.y, b.extents.z))) * CoconutScale;
            }
        }

        /// <summary>
        /// Which way a coconut leaves <paramref name="from"/> (and the pot's top faces): at whatever the caster's centre dot is
        /// on (no further than <see cref="CoconutAimReach"/>, so the aim turns smoothly with the view), tipped up <see cref="CoconutLoft"/>.
        /// </summary>
        public static Vector3 CoconutAim(Combatant c, Vector3 from)
        {
            Vector3 d = AimPoint(c, CoconutAimReach) - from;
            if (d.sqrMagnitude < 0.04f) d = Quaternion.Euler(c.ViewPitch, c.ViewYaw, 0f) * Vector3.forward;
            d.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, d);
            if (side.sqrMagnitude < 1e-4f) return d;
            return Quaternion.AngleAxis(-CoconutLoft, side.normalized) * d;
        }

        /// <summary>How big the coconut in the pot is at <paramref name="t"/> s from the cast (<see cref="CoconutScale"/>: grown; 0: none left).</summary>
        public static float CoconutInPot(float t) => CoconutScale * CoconutInPot01(t);

        static float CoconutInPot01(float t)
        {
            if (t < CoconutFirst) return Mathf.Lerp(CoconutSeed, 1f, Mathf.Clamp01(t / CoconutGrow));
            float since = t - CoconutFirst;
            int k = Mathf.FloorToInt(since / CoconutEvery);
            if (k >= CoconutShots - 1) return 0f; // (the last one's gone)
            return Mathf.Lerp(CoconutSeed, 1f, Mathf.Clamp01((since - k * CoconutEvery) / (CoconutEvery * 0.8f)));
        }

        /// <summary>How far the pot is turned forward (0 upright .. 1 its top facing the aim) at <paramref name="t"/> s from the cast.</summary>
        public static float CoconutTurn(float t)
        {
            float u = Mathf.Clamp01((t - CoconutGrow) / CoconutTilt);
            return u * u * (3f - 2f * u);
        }
    }
}
