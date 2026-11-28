using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Sizes and timings for the Pantheon cards (Zeus, Demeter, Apollo). What's drawn and what the server does both read these.
    /// </summary>
    public static partial class SpellPlans
    {
        // ---------------------------------------------------------------- Zeus
        public const float ZeusCast = 0.5f;                  // the left hand raised to the sky...
        public const int ZeusCircles = 10;                   // ...then this many yellow rune circles round the caster...
        public const float ZeusSpread = 7.5f;                // ...anywhere within this of them (m)...
        public const float ZeusCircleRadius = 1f;            // ...each this big...
        public const float ZeusGap = 0.1f;                   // ...one after another this far apart...
        public const float ZeusDraw = 0.3f;                  // ...each written in this long, then the bolt strikes it
        public const float ZeusBlast = 1.5f;                 // the explosion on the circle: hurts within this (drawn this big)
        public const float ZeusCrater = 1.25f;               // voxels broken out within this of the circle's middle
        public const float ZeusDamage = 15f;
        public const float ZeusKnock = 9f, ZeusKnockUp = 9f, ZeusRagdoll = 1.2f;
        public const float ZeusSky = 28f;                    // the bolt comes down from this high above the circle
        /// <summary>Lightning: hot yellow.</summary>
        public static readonly Color ZeusYellow = new(4.2f, 3.4f, 0.55f, 1f), ZeusCore = new(5f, 4.8f, 3.4f, 1f);

        /// <summary>When circle <paramref name="k"/> is struck, counted from when the circles start.</summary>
        public static float ZeusStrikeAt(int k) => k * ZeusGap + ZeusDraw;

        // ---------------------------------------------------------------- Demeter
        public const float WheatRaise = 0.3f;                // both hands raised halfway, then the wheat is there
        public const float WheatRadius = 3f;                 // a field this wide round the caster
        public const float WheatTime = 20f;                  // standing this long
        public const float WheatHeight = 2.05f;              // tall enough to hide anyone in it
        public const float WheatSpacing = 0.6f;              // a clump of stalks every this far (each on the voxel under it)
        public const int WheatStalks = 5;                    // stalks in a clump
        public const float WheatGrow = 0.3f;                 // springing up (and shrinking away at the end, or when its ground goes)
        /// <summary>Straw gold (gently above 1: a field of it would bloom into a haze).</summary>
        public static readonly Color WheatStraw = new(1.35f, 1.05f, 0.4f, 1f), WheatHead = new(1.9f, 1.45f, 0.45f, 1f);

        // ---------------------------------------------------------------- Apollo
        public const float SongCrouch = 0.3f;                // crouched to the ground, not moving...
        public const float SongRange = 16f;                  // ...then a wave of song rolls forward this far...
        public const float SongSpeed = 44f;                  // ...this fast...
        public const float SongWidth = 3f;                   // ...this wide
        public const float SongDamage = 22f;                 // an enemy it reaches: thrown straight up, ragdolled
        public const float SongKnockUp = 15f, SongRagdoll = 1.4f;
        public const float SongBuff = 3f;                    // an ally it reaches (and its caster, at once): faster this long...
        public const float SongSpeedScale = 1.5f;            // ...by this much
        public const float SongStaffGap = 0.16f;             // the wave is a musical staff: five lines this far apart...
        public const float SongLift = 0.35f;                 // ...the lowest this high off the ground
        public static readonly Color SongGold = new(4f, 2.9f, 0.7f, 1f);

        // ---------------------------------------------------------------- Ares
        public const float AresKneel = 2f;                   // on both knees, hands clasped, not moving...
        public const float AresBehind = 3f;                  // ...then Ares comes down out of the sky this far behind the caster...
        public const float AresSky = 30f;                    // ...from this high up...
        public const float AresFall = 45f;                   // ...this fast, smashing through whatever's breakable on the way
        public const float AresSmash = 1.1f;                 // (what's this close to the middle of his body breaks as he goes)
        public const float AresBlast = 4f;                   // landing: an explosion this wide...
        public const float AresSummonerShare = 0.5f;         // ...that always takes this much of the caster's health,
        public const float AresSummonerKnock = 20f, AresSummonerKnockUp = 14f, AresSummonerRagdoll = 2.2f; // and throws them hard
        public const float AresBlastDamage = 20f;            // anyone else in it
        public const float AresBlastKnock = 16f, AresBlastKnockUp = 12f, AresBlastRagdoll = 1.8f;
        public const float AresHealth = 300f;
        public const float AresWalk = 5.5f;                  // walking at the nearest player (through walls: smashed as he meets them)
        public const float AresRest = 1.2f;                  // between moves
        public const float AresHopAbove = 1.2f;              // his target this much higher than him: now and then (about every this long, at random)...
        public const float AresHopEvery = 1.2f;
        public const float AresHop = 12f;                    // ...a hop up this fast (through whatever breakable is above)
        public const float AresLeapRange = 16f;              // Descending Hammer: leaps at them from within this...
        public const float AresLeapUp = 5f;                  // ...arcing this high over the straight line...
        public const float AresLeapSpeed = 16f;              // ...covering ground this fast
        public const float AresSpinRange = SpinMaxRange * 0.5f; // Hammer Spin: from within this, uncharged, half the full length...
        public const float AresSpinPace = 0.25f;             // ...at a quarter of the speed
        public const float AresFlowRange = FlowDistance;     // Flowing Cut: from within this, at full charge
        /// <summary>Ares' skin: war red.</summary>
        public static readonly Color AresSkin = new(0.78f, 0.22f, 0.18f, 1f);

        /// <summary>How far the wave has rolled <paramref name="t"/> s after it set off.</summary>
        public static float SongFront(float t) => Mathf.Clamp(t * SongSpeed, 0f, SongRange);
        public static float SongTime => SongRange / SongSpeed;
    }
}
