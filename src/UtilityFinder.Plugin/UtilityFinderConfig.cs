using System.Text.Json.Serialization;
using CounterStrikeSharp.API.Core;
using UtilityFinder.Model;

namespace UtilityFinder;

/// <summary>Saved by CounterStrikeSharp in configs/plugins/UtilityFinder/UtilityFinder.json.</summary>
public sealed class UtilityFinderConfig : BasePluginConfig
{
    /// <summary>A copy to change for one search (its setup's importance of the weights).</summary>
    public UtilityFinderConfig Copy() => (UtilityFinderConfig)MemberwiseClone();

    // ---- Target defaults (units) ----
    [JsonPropertyName("RadiusSmoke")] public float RadiusSmoke { get; set; } = 24f;
    [JsonPropertyName("RadiusHE")] public float RadiusHE { get; set; } = 64f;
    [JsonPropertyName("RadiusMolly")] public float RadiusMolly { get; set; } = 48f;
    [JsonPropertyName("RadiusFlash")] public float RadiusFlash { get; set; } = 64f;
    [JsonPropertyName("FlashHitMode")] public FlashHitMode FlashHitMode { get; set; } = FlashHitMode.Effect;
    /// <summary>Effect hit test: seconds of fully white screen every viewpoint must get (or as much as the flash point itself gives it).</summary>
    [JsonPropertyName("FlashMinWhite")] public float FlashMinWhite { get; set; } = 1f;
    [JsonPropertyName("FlashDefaultDistance")] public float FlashDefaultDistance { get; set; } = 300f;

    // ---- Search ----
    [JsonPropertyName("GridStep")] public float GridStep { get; set; } = 32f;
    [JsonPropertyName("MaxPositions")] public int MaxPositions { get; set; } = 60;
    [JsonPropertyName("Techniques")] public List<Technique> Techniques { get; set; } =
        [Technique.Stand, Technique.JumpThrow, Technique.RunJumpThrow, Technique.WalkJumpThrow];
    /// <summary>Also jumpthrows crouched from start to end: the eye is 18 u lower, so the grenade starts lower.</summary>
    [JsonPropertyName("CrouchJumpThrows")] public bool CrouchJumpThrows { get; set; } = true;
    /// <summary>Throws without a jump: crouched, or let go while walking or running.</summary>
    [JsonPropertyName("CrouchThrows")] public bool CrouchThrows { get; set; } = true;
    [JsonPropertyName("WalkThrows")] public bool WalkThrows { get; set; } = true;
    [JsonPropertyName("RunThrows")] public bool RunThrows { get; set; } = true;
    /// <summary>Everything the search throws. (The later ones have their own switches: configs saved before them list only the others.)</summary>
    [JsonIgnore] public List<Technique> ActiveTechniques
    {
        get
        {
            var all = Techniques.ToList();
            if (CrouchJumpThrows) all.Add(Technique.CrouchJumpThrow);
            if (CrouchThrows) all.Add(Technique.CrouchThrow);
            if (WalkThrows) all.Add(Technique.WalkThrow);
            if (RunThrows) all.Add(Technique.RunThrow);
            return all.Distinct().ToList();
        }
    }
    [JsonPropertyName("RefineCandidates")] public int RefineCandidates { get; set; } = 40;
    [JsonPropertyName("ToleranceCandidates")] public int ToleranceCandidates { get; set; } = 15;
    [JsonPropertyName("MaxConcurrentProjectiles")] public int MaxConcurrentProjectiles { get; set; } = 48;
    [JsonPropertyName("SearchTimescale")] public float SearchTimescale { get; set; } = 4f;
    [JsonPropertyName("SimTimeout")] public float SimTimeout { get; set; } = 12f;
    /// <summary>Molotov searches: this many of the best lineups are lit for real, each with the throw's small variations.</summary>
    [JsonPropertyName("FireCheckLineups")] public int FireCheckLineups { get; set; } = 16;
    [JsonPropertyName("RunUpDistance")] public float RunUpDistance { get; set; } = 100f;

    // ---- Precision score mapping (log scale between floor and ceiling) ----
    [JsonPropertyName("AimTolFloor")] public float AimTolFloor { get; set; } = 0.05f;
    [JsonPropertyName("AimTolCeil")] public float AimTolCeil { get; set; } = 1.0f;
    [JsonPropertyName("PosTolFloor")] public float PosTolFloor { get; set; } = 1f;
    [JsonPropertyName("PosTolCeil")] public float PosTolCeil { get; set; } = 16f;

    // ---- Timing ----
    [JsonPropertyName("RunSpeed")] public float RunSpeed { get; set; } = 250f;
    [JsonPropertyName("SetupAnchored")] public float SetupAnchored { get; set; } = 1.0f;
    [JsonPropertyName("SetupFree")] public float SetupFree { get; set; } = 1.5f;
    [JsonPropertyName("SmokeBloom")] public float SmokeBloom { get; set; } = 1.0f;
    [JsonPropertyName("ArriveWindow")] public float ArriveWindow { get; set; } = 1.5f;
    [JsonPropertyName("ArriveSlack")] public float ArriveSlack { get; set; } = 0.3f;
    [JsonPropertyName("EnemyAreaRadius")] public float EnemyAreaRadius { get; set; } = 128f;
    [JsonPropertyName("TimingSaturation")] public float TimingSaturation { get; set; } = 1.5f;

    // ---- Ranking weights ----
    [JsonPropertyName("WeightTiming")] public float WeightTiming { get; set; } = 0.4f;
    [JsonPropertyName("WeightPrecision")] public float WeightPrecision { get; set; } = 0.4f;
    [JsonPropertyName("WeightComplexity")] public float WeightComplexity { get; set; } = 0.2f;
    /// <summary>Weight of "easy to recreate": a distinct aim reference and a spot you can walk into.</summary>
    [JsonPropertyName("WeightEase")] public float WeightEase { get; set; } = 0.4f;

    /// <summary>Search aims at corners and edge intersections from anchored spots (fast pre-screen, engine confirm).</summary>
    [JsonPropertyName("ReferenceSearch")] public bool ReferenceSearch { get; set; } = true;
    /// <summary>Spots per throw area for the reference search (corners and walls first, then a free grid at GridStep/2).</summary>
    [JsonPropertyName("MaxSpots")] public int MaxSpots { get; set; } = 400;
    /// <summary>
    /// When the lineups found stand at fewer places than this (spots 64 u apart), the search goes on: more corner and wall
    /// spots in the areas, then those up to NearOutline outside of them, then open spots. 0 = off.
    /// </summary>
    [JsonPropertyName("MinPlaces")] public int MinPlaces { get; set; } = 4;
    /// <summary>How far outside a throw area a corner or wall spot may be to be tried after the ones inside (units, 0 = never).</summary>
    [JsonPropertyName("NearOutline")] public float NearOutline { get; set; } = 128f;
    /// <summary>From corners and spawns also try one step to the side with the aim fixed, until the crosshair crosses an edge, and throw from there.</summary>
    [JsonPropertyName("SideSteps")] public bool SideSteps { get; set; } = true;
    /// <summary>Aim references tried per spot, best first.</summary>
    [JsonPropertyName("MaxRefsPerSpot")] public int MaxRefsPerSpot { get; set; } = 250;
    /// <summary>Pre-screened lineups thrown in the engine for confirmation.</summary>
    [JsonPropertyName("ConfirmCandidates")] public int ConfirmCandidates { get; set; } = 60;
    /// <summary>Sideways range of throw directions, degrees either side of the target (bank shots need room).</summary>
    [JsonPropertyName("AimConeYaw")] public float AimConeYaw { get; set; } = 90f;
    /// <summary>
    /// Free spots (no wall to walk into) are only searched when no corner, wall-end or wall spot gives a lineup.
    /// Set to true to always include them.
    /// </summary>
    [JsonPropertyName("AlwaysUseFreeSpots")] public bool AlwaysUseFreeSpots { get; set; } = false;
    /// <summary>
    /// Scan every aim from each spot (not only geometry corners): hits get the surface under the crosshair as the aim
    /// point, a texture detail the player picks inside the drawn window.
    /// </summary>
    [JsonPropertyName("AimScan")] public bool AimScan { get; set; } = true;
    /// <summary>Put aims on clear details in the map's textures, mark floor details for open spots, time releases on texture lines.</summary>
    [JsonPropertyName("TextureDetails")] public bool TextureDetails { get; set; } = true;
    /// <summary>Also look for aim points from a crouched eye: line up crouching, stand up, throw (standing throws and jumpthrows).</summary>
    [JsonPropertyName("CrouchAim")] public bool CrouchAim { get; set; } = true;
    /// <summary>Aim scan: yaw range either side of the target, and grid step (degrees).</summary>
    [JsonPropertyName("ScanYaw")] public float ScanYaw { get; set; } = 25f;
    [JsonPropertyName("ScanStep")] public float ScanStep { get; set; } = 2f;

    // ---- UI ----
    /// <summary>Marks the spawns a Premier match uses, for the side that throws.</summary>
    [JsonPropertyName("SpawnMarkers")] public bool SpawnMarkers { get; set; } = true;
    /// <summary>Degrees from the aim point to where the ring's guide lines start, for players who join.</summary>
    [JsonPropertyName("GuideGap")] public float GuideGap { get; set; } = 0.5f;
    [JsonPropertyName("OpenMenuOnJoin")] public bool OpenMenuOnJoin { get; set; } = true;
    /// <summary>Distance of the floating explanation panel from the eye, in units (closer = larger).</summary>
    [JsonPropertyName("PanelDistance")] public float PanelDistance { get; set; } = 24f;
    /// <summary>Text line height as a fraction of the panel distance (0.045 ≈ 2.6° ≈ 35 px at 1080p).</summary>
    [JsonPropertyName("PanelTextScale")] public float PanelTextScale { get; set; } = 0.045f;
    /// <summary>Pictures for the throw (crouch, jumpthrow, mouse button) in the hint box; the words are there either way.</summary>
    [JsonPropertyName("HintIcons")] public bool HintIcons { get; set; } = true;
    /// <summary>Use the plugin's own crouch and jumpthrow pictures, served by the plugin to the players on the server. Off: only the game's own pictures.</summary>
    [JsonPropertyName("OwnIcons")] public bool OwnIcons { get; set; } = true;
    /// <summary>
    /// Where friends on the internet get these pictures: a web folder with the files of icons_web, as "https://.../" or with {name} for the
    /// file name without ".png". Their way to the server is Steam's relay, which carries no pictures. Empty: they see the game's own.
    /// </summary>
    [JsonPropertyName("IconUrl")] public string IconUrl { get; set; } = "https://raw.githubusercontent.com/xEcho1/utilityfinder/main/icons_web/";
    /// <summary>Developer check: after each real throw, throw a simulated copy and log how far apart they land.</summary>
    [JsonPropertyName("TwinCheck")] public bool TwinCheck { get; set; }
    /// <summary>Give smoke, 2 flashes, HE and molotov/incendiary on every spawn.</summary>
    [JsonPropertyName("GiveNadesOnSpawn")] public bool GiveNadesOnSpawn { get; set; } = true;
    [JsonPropertyName("HoldUseSeconds")] public float HoldUseSeconds { get; set; } = 0.5f;
    [JsonPropertyName("ShowTips")] public bool ShowTips { get; set; } = true;
}
