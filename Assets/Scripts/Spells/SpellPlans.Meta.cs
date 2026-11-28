using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Sizes and timings for the Meta cards (Power-Up, Final Form, Check Point, AoE, DoT; all turquoise), the Hands cards
    /// (Flurry of Blows, Knuckle Down, Second Wind, L.D.P.B.; warm skin orange) and Seismic Stomp (Ground). What's drawn
    /// and what the server does both read these.
    /// </summary>
    public static partial class SpellPlans
    {
        /// <summary>Meta: turquoise. Hands: a warm, punchy orange.</summary>
        public static readonly Color MetaTurquoise = new(0.3f, 3.2f, 2.7f, 1f), HandsOrange = new(3.6f, 1.7f, 0.45f, 1f);

        // ---------------------------------------------------------------- Seismic Stomp
        public const float StompSpeed = 38f;                 // driven down along the aim this fast (only from the air)...
        public const float StompMinDown = 0.45f;             // ...never flatter than this much straight down
        public const float StompMaxFall = 20f;               // the slam is at its hardest after falling this far...
        public const float StompMinDamage = 6f, StompMaxDamage = 30f;
        public const float StompMinUp = 6f, StompMaxUp = 17f; // ...everyone round the landing thrown up this fast
        public const float StompRagdoll = 0.8f;
        public const float StompRadius = 3.5f;               // ...within this of where you land (drawn this wide)
        public const float StompMaxTime = 3f;                // (never landed by then: no slam)

        /// <summary>How hard the slam is (0..1) after falling <paramref name="fell"/> m.</summary>
        public static float StompPower(float fell) => Mathf.Clamp01(fell / StompMaxFall);

        // ---------------------------------------------------------------- Power-Up
        public const float PowerTime = 3f;                   // this long:
        public const float PowerSpeed = 1.5f, PowerJump = 1.5f; // faster, jumping higher...
        public const float PowerGuard = 0.85f;               // ...and hurt this much by other players

        // ---------------------------------------------------------------- Final Form
        public const float FinalKneel = 0.8f;                // on both knees, sacrificing themself...
        public const float FinalLifePerMana = 6f;            // ...then a body with this much life for each mana spent
        public const float FinalCooldown = 3f;               // its three cards: free, each this long between casts
        public const float FinalBiteSpeed = 2f;              // Infectious Bite: flung twice as fast...
        public const float FinalBiteHeal = 4f;               // ...healing this much on a bite (and nobody turns)
        public const int FinalWallScale = 2;                 // Summon Wall: twice as long, thick and tall
        public static readonly Color FinalSkin = new(0.2f, 0.19f, 0.25f, 1f); // the form's body: near black (its horns and wings glow)
        public const float FinalIdle = 5f;                   // not hurt another player for this long...
        public const float FinalBurn = 4f;                   // ...and it takes this much a second until they do

        // ---------------------------------------------------------------- Check Point
        public const float MarkTime = 7f;                    // cast again within this to go back to it; at the end, you're taken back
        public const float MarkClasp = 0.3f;                 // (the hands clasped together briefly as it's set)

        // ---------------------------------------------------------------- AoE
        public const float PulseRadius = 4f;
        public const float PulseDamage = 8f;
        public const float PulseKnock = 7f, PulseKnockUp = 3f; // a little shove, no ragdoll
        public const float PulseTime = 0.25f;                // (the ring racing out to its edge)

        // ---------------------------------------------------------------- DoT
        public const float DotPick = 3f;                     // the target: whoever's nearest where the centre dot is, within this of it
        public const float DotReach = 40f;                   // (how far the centre dot looks)
        public const float DotOrbSpeed = 13f;                // a homing orb, this fast...
        public const float DotOrbRadius = 0.25f;
        public const float DotOrbLife = 5f;
        public const float DotTime = 4f;                     // ...hitting: this long, reset whenever they're hurt by anything else...
        public const float DotDamage = 3f;                   // ...this much each second

        // ---------------------------------------------------------------- Flurry of Blows
        public const float FlurryDrain = 3f;                 // mana a second while it goes (nothing refills meanwhile)
        public const float FlurryEvery = 1f / 9f;            // a punch this often, left and right turn about
        public const float FlurryDamage = 2f;
        public const float FlurryReach = 1.9f;               // in front, this far (hips to hips)...
        public const float FlurryAngle = 55f;                // ...within this of straight ahead
        public const float FlurryKnock = 2.5f;
        public const int FlurryCombo = 3;                    // this many punches on someone within...
        public const float FlurryComboTime = 1.3f;           // ...this long: ragdolled
        public const float FlurryRagdoll = 1f, FlurryComboKnock = 7f, FlurryComboUp = 4f;

        // ---------------------------------------------------------------- Knuckle Down
        public const float KnuckleFull = 2f;                 // held this long: as hard as it gets
        public const float KnuckleMinDamage = 6f, KnuckleMaxDamage = 20f;
        public const float KnuckleAhead = 1.3f;              // the fist comes down this far in front
        public const float KnuckleHitLength = 6f, KnuckleHitWidth = 5.2f; // everyone in this box in front is hit
        public const float KnuckleKnock = 8f, KnuckleKnockUp = 6f, KnuckleRagdoll = 0.8f;
        public const float KnuckleMinCrater = 0.6f, KnuckleMaxCrater = 1.4f; // the ground broken this far round the fist
        public const int KnuckleMinChunks = 3, KnuckleMaxChunks = 10; // chunks of it flung forward...
        public const float KnuckleChunkSpeed = 15f;          // ...this fast, a little up, spread out...
        public const int KnuckleChunkCells = 3;              // ...each a block of the ground this many voxels a side (looking just like broken ground)...
        public const float KnuckleChunkRadius = KnuckleChunkCells * 0.25f * 0.5f; // ...this big: they stop enemy projectiles, and break a little ground where they land
        public const float KnuckleChunkBreak = 0.45f;
        public const float KnuckleChunkLife = 3f;
        public const float ChunkGravity = 22f;
        public const float KnuckleSlamTime = 0.25f;          // the punch down

        /// <summary>How much of its full force a Knuckle Down held this long has (0..1).</summary>
        public static float KnuckleCharge(float held) => Mathf.Clamp01(held / KnuckleFull);

        // ---------------------------------------------------------------- Second Wind
        public const float WindSwitch = 1f;                  // arms crossed (or uncrossed): it takes effect after this long
        public const float WindHeal = 1f;                    // health a second while it's on (no mana meanwhile)

        // ---------------------------------------------------------------- L.D.P.B.
        public const float LdpbReach = 1f;                   // whoever's nearest the centre dot, no further than this from you (body to body)...
        public const float LdpbLift = 0.3f;                  // ...swung up onto the shoulders...
        public const float LdpbRise = 22.6f;                 // ...then up into the air this fast (twice as high as 16 m/s)...
        public const float LdpbGlint = 0.25f;                // ...the eyes glint at the top for this long...
        public const float LdpbDive = 34f;                   // ...then straight back down this fast
        public const float LdpbDamage = 50f;                 // landing: this much, and thrown along the aim
        public const float LdpbThrow = 16f, LdpbThrowUp = 6f, LdpbRagdoll = 2f;
        public const float LdpbBlast = 3f;                   // and a blast at the feet: everyone else this close...
        public const float LdpbBlastDamage = 10f, LdpbBlastKnock = 10f, LdpbBlastKnockUp = 7f, LdpbBlastRagdoll = 1.2f;
        public const float StompMinCrater = 0.5f, StompMaxCrater = 1.8f; // Seismic Stomp breaks the ground this far round its landing (with how far it fell)
        public const float LdpbMaxTime = 4f;                 // (never landed by then: let go)
        public const float LdpbShoulders = 1.05f;            // the held body lies this far above the hips

        /// <summary>Where someone held over <paramref name="by"/>'s shoulders has their hips.</summary>
        public static Vector3 CarryPoint(Combatant by) => by.transform.position + Vector3.up * (LdpbShoulders * BodyGrow(by));
    }
}
