using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Sizes and timings for True Blade (a secret Blade card). It evolves: each cast that lands on an enemy raises its
    /// cost (= its level) by one, 1 to 10 (13 with a Temperance's mana), and each level is a different cut. Most are
    /// Severance's invisible crescent, flying twice as far. What's drawn and what the server does both read these.
    /// </summary>
    public static partial class SpellPlans
    {
        // ---------------------------------------------------------------- levels
        public const int TrueTop = 10, TrueCrowned = 13;

        /// <summary>The highest level this mana cap can pay for: 13 if it can, else up to 10.</summary>
        public static int TrueHighest(int manaCap) => manaCap >= TrueCrowned ? TrueCrowned : Mathf.Clamp(manaCap, 1, TrueTop);

        /// <summary>
        /// The level after one that landed: one up to 10; 10 goes to 13 only for a mana cap that can pay it. The highest the
        /// cap can pay for, landed: back to 1.
        /// </summary>
        public static int TrueNext(int level, int manaCap)
        {
            if (level >= TrueHighest(manaCap)) return 1;
            if (level < TrueTop) return Mathf.Max(1, level + 1);
            return TrueCrowned;
        }

        public static bool TrueLevelValid(int level) => level >= 1 && level <= TrueTop || level == TrueCrowned;

        // ---------------------------------------------------------------- timings
        public const float TrueWindup = 0.3f;                // the gesture before most levels act
        public const float TrueBlinkDistance = 20f, TrueBlinkTime = 0.05f; // 4: a blink (there at once) straight ahead, level; the slashes land just after
        public const float TrueBlinkHalfWidth = 1.5f;
        public const float TrueBlinkDamage = 5f, TrueBlinkKnock = 10f, TrueBlinkKnockUp = 7f, TrueBlinkRagdoll = 1.1f;
        public const float TrueRushTime = SiphonTime;        // 5: Mana Siphon's rush...
        public const float TrueGrabRaise = 1f;              // ...the first one in reach is lifted by the head, slowly, this long...
        public const float TrueGrabSlashes = 0.5f;          // ...then slashed over this long...
        public const float TrueGrabTime = TrueGrabRaise + TrueGrabSlashes;
        public const int TrueGrabStrikes = 5;                // ...slashed this many times...
        public const float TrueGrabDamage = 4f;
        public const float TrueGrabKnock = 22f, TrueGrabKnockUp = 12f, TrueGrabRagdoll = 2.2f; // ...and flung away
        public const int TrueBarrage = 6;                    // 6: this many slashes...
        public const float TrueBarrageGap = 0.1f;            // ...this far apart
        public const float TrueBarrageTime = TrueWindup + TrueBarrage * TrueBarrageGap;
        public const float TrueBarrageRoll = 30f;            // ...each rolled up to this far either way from level
        public const float TrueStarDamage = 25f;             // 7: landing from the leap: 4 cuts down through where you land
        public const int TrueStarCuts = 4;
        public const float TrueStarKnock = 18f, TrueStarKnockUp = 14f, TrueStarRagdoll = 2.2f;
        public const float TrueFloatUp = 11f;                // 8: the leap, then floating down slowly...
        public const float TrueFloatFall = 1.2f;             // ...falling no faster than this (m/s)
        public const float TrueRainDelay = 0.5f;             // ...this long after the leap the rain starts...
        public const int TrueRainCuts = 16;                  // ...this many, this far apart
        public const float TrueRainGap = 0.1f;
        public const float TrueRainStart = TrueWindup + TrueRainDelay;
        public const float TrueRainEnd = TrueRainStart + TrueRainCuts * TrueRainGap;
        public const float TrueGlint = 1.5f;                 // 9: the raised hand glints this long, then points
        public const float TrueDomainDelay = 0.8f;           // 10: hands clasped (only this part can be interrupted)...
        public const float TrueDomainRadius = 7.5f;          // ...then a white ring this big (13: half again, and the ground in it is vaporised)
        public const float TrueCrownScale = 1.5f;
        public const float TrueDomainTime = 5f;
        public const float TrueDomainGap = 0.2f;             // a slash on everyone in it this often
        public const float TrueDomainDamage = 4f, TrueDomainKnock = 5f, TrueDomainKnockUp = 4f, TrueDomainRagdoll = 0.5f;

        /// <summary>The domain's radius: level 10's, or 13's.</summary>
        public static float TrueDomainRadiusOf(bool crowned) => crowned ? TrueDomainRadius * TrueCrownScale : TrueDomainRadius;

        /// <summary>How long casting each level keeps its caster busy.</summary>
        public static float TrueCastTime(int level) => level switch
        {
            4 => TrueWindup + TrueBlinkTime + 0.15f,
            5 => TrueWindup + TrueRushTime + 0.1f,
            6 => TrueBarrageTime + 0.1f,
            7 => HammerCrouch + 0.1f,                       // (the leap itself keeps you busy until you land)
            8 => TrueRainEnd + 0.1f,
            9 => TrueGlint + 0.3f,
            10 or 13 => TrueDomainDelay + 0.1f,
            _ => TrueWindup + 0.1f,
        };

        // ---------------------------------------------------------------- the invisible cuts
        /// <summary>A kind of cut in flight: its size (half its width tip to tip), how far and fast it goes, what it does.</summary>
        public struct TrueCut
        {
            public float half, speed, range, grow, thick;   // grow: as wide again as this by the end of its range
            public float damage, knockOut, knockUp, ragdoll;
        }

        public const byte TrueCutSmall = 0, TrueCutTall = 1, TrueCutBarrage = 2, TrueCutRain = 3, TrueCutGreat = 4, TrueCutStar = 5;

        public static TrueCut TrueCutOf(byte kind) => kind switch
        {
            // 1, 2: Severance's crescent, a little smaller, twice as far (no throw)
            TrueCutSmall => new TrueCut { half = 2f, speed = 30f, range = SeveranceRange * 2f, grow = 1f, thick = SeveranceHalfHeight, damage = 5f },
            // 3: stood on end
            TrueCutTall => new TrueCut { half = 1.8f, speed = 30f, range = SeveranceRange * 2f, grow = 1f, thick = SeveranceHalfHeight, damage = 12f, knockOut = 9f, knockUp = 6f, ragdoll = 1f },
            // 6: a flurry of them, each a small throw
            TrueCutBarrage => new TrueCut { half = 1.5f, speed = 32f, range = SeveranceRange * 2f, grow = 1f, thick = SeveranceHalfHeight, damage = 5f, knockOut = 5f, knockUp = 3.5f, ragdoll = 0.6f },
            // 8: rained down from the air
            TrueCutRain => new TrueCut { half = 1.5f, speed = 32f, range = 22f, grow = 1f, thick = SeveranceHalfHeight, damage = 3f, knockOut = 6f, knockUp = 4f, ragdoll = 0.7f },
            // 9: the great one, growing as it goes (Heavenly Slash's way), cutting through everything breakable
            TrueCutGreat => new TrueCut { half = 1.6f, speed = 40f, range = 40f, grow = 4f, thick = 0.4f, damage = 55f, knockOut = 20f, knockUp = 10f, ragdoll = 2.2f },
            // 7: straight down through where you landed, 10 m across
            TrueCutStar => new TrueCut { half = 5f, speed = 45f, range = 11f, grow = 1f, thick = 0.75f, damage = TrueStarDamage, knockOut = TrueStarKnock, knockUp = TrueStarKnockUp, ragdoll = TrueStarRagdoll },
            _ => new TrueCut { half = 2f, speed = 30f, range = 10f, grow = 1f, thick = SeveranceHalfHeight, damage = 5f },
        };

        /// <summary>How big a cut is (times its own size) with its middle <paramref name="along"/> metres out.</summary>
        public static float TrueScale(in TrueCut k, float along) => 1f + (k.grow - 1f) * Mathf.Clamp01(along / Mathf.Max(0.01f, k.range));

        /// <summary>A point on a cut's arc (s from -1 at one tip to 1 at the other), in its own space (x across, z along), at scale 1.</summary>
        public static Vector3 TrueArc(in TrueCut k, float s) => new(s * k.half, 0f, -k.half * (SeveranceBow / SeveranceHalfWidth) * s * s);

        /// <summary>Is a ball touching a cut's band, whose middle has swept from <paramref name="back"/> to <paramref name="front"/> metres along?</summary>
        public static bool TrueTouches(in TrueCut k, Vector3 origin, Quaternion rot, float back, float front, Vector3 p, float radius)
        {
            float sc = TrueScale(k, front);
            Vector3 l = Quaternion.Inverse(rot) * (p - origin);
            float half = k.half * sc, thick = k.thick * sc;
            if (Mathf.Abs(l.x) > half + radius || Mathf.Abs(l.y) > thick + radius) return false;
            float s = Mathf.Clamp(l.x / half, -1f, 1f);
            float arc = TrueArc(k, s).z * sc;
            return l.z >= back + arc - radius - 0.15f && l.z <= front + arc + radius + 0.15f;
        }

        /// <summary>A cut's orientation: flying along <paramref name="dir"/>, rolled <paramref name="roll"/> degrees about it (0: level).</summary>
        public static Quaternion TrueRotation(Vector3 dir, float roll)
        {
            dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward;
            Vector3 up = Mathf.Abs(dir.y) > 0.98f ? Vector3.forward : Vector3.up;
            return Quaternion.LookRotation(dir, up) * Quaternion.Euler(0f, 0f, roll);
        }

        /// <summary>Level 7's cuts: straight down, the <paramref name="i"/>th of them turned this far round (they cross like a star).</summary>
        public static Quaternion TrueStarRotation(float yaw, int i)
        {
            Vector3 across = Quaternion.Euler(0f, yaw + i * 180f / TrueStarCuts, 0f) * Vector3.right;
            // flying down (z), the crescent's width (x) along `across`
            return Quaternion.LookRotation(Vector3.down, Vector3.Cross(across, Vector3.down));
        }

        /// <summary>Where the body of someone held up by the head is: hanging below the holder's right hand (its ragdoll's head is in the hand).</summary>
        public static Vector3 TrueGrabPoint(Combatant holder) => SpellVisuals.RightHand(holder) + Vector3.down * 0.75f;
    }
}
