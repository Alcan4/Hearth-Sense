using System;
using System.Linq;
using HearthSense.Diagnosis;
using HearthSense.SmokePath;
using HearthSense.Patches;
using HearthSense.Support;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using LocalizationManager;
using UnityEngine;

namespace HearthSense;

[BepInPlugin(guid, modname, version)]
[BepInDependency(ComfortTweaksGuid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(Hotkeys.KeymasterGuid, BepInDependency.DependencyFlags.SoftDependency)]
public class HearthSense : BaseUnityPlugin
{
    private const string guid = "xyz.alcan.hearthsense";
    private const string modname = "Hearth Sense";
    public const string version = "1.0.0";
    internal const string ComfortTweaksGuid = "xyz.alcan.comfortcalc";

    internal static ManualLogSource logger = null!;
    private Harmony harmony = null!;
    private int order;

    #region ConfigEntries

    // 1. General
    internal static ConfigEntry<bool> modEnabled = null!;
    internal static ConfigEntry<bool> quietFrames = null!;

    // 2. Hover diagnosis
    internal static ConfigEntry<bool> hoverEnabled = null!;
    internal static ConfigEntry<KeyboardShortcut> inspectHotkey = null!;
    internal static ConfigEntry<float> inspectSeconds = null!;
    internal static ConfigEntry<float> fadeSeconds = null!;
    internal static ConfigEntry<bool> visualsOnHover = null!;
    internal static ConfigEntry<bool> alwaysShowDetails = null!;
    internal static ConfigEntry<bool> showFixes = null!;
    internal static ConfigEntry<bool> showAllGood = null!;
    internal static ConfigEntry<Color> problemColor = null!;
    internal static ConfigEntry<Color> fixColor = null!;
    internal static ConfigEntry<Color> goodColor = null!;
    internal static ConfigEntry<Color> infoColor = null!;
    internal static ConfigEntry<bool> highlightCulprits = null!;
    internal static ConfigEntry<Color> highlightColor = null!;
    internal static ConfigEntry<bool> showCoverRays = null!;
    internal static ConfigEntry<bool> coverRaysOnlyWhenProblem = null!;
    internal static ConfigEntry<Color> gapRayColor = null!;
    internal static ConfigEntry<Color> coveredRayColor = null!;
    internal static ConfigEntry<float> gapRayLength = null!;

    // 3. What to diagnose
    internal static ConfigEntry<bool> checkFires = null!;
    internal static ConfigEntry<bool> checkBeds = null!;
    internal static ConfigEntry<bool> leaveBedsToComfortTweaks = null!;
    internal static ConfigEntry<bool> checkFermenters = null!;
    internal static ConfigEntry<bool> checkBeehives = null!;
    internal static ConfigEntry<bool> checkSmelters = null!;
    internal static ConfigEntry<bool> checkCraftingStations = null!;
    internal static ConfigEntry<bool> checkCrops = null!;
    internal static ConfigEntry<bool> checkCreatures = null!;
    internal static ConfigEntry<bool> checkTravel = null!;
    internal static ConfigEntry<bool> checkRain = null!;
    internal static ConfigEntry<bool> checkPlacement = null!;
    internal static ConfigEntry<bool> checkGhost = null!;
    internal static ConfigEntry<bool> showBaseZone = null!;

    // 4. Support
    internal static ConfigEntry<SupportHoverMode> supportOnHover = null!;
    internal static ConfigEntry<bool> supportColours = null!;
    internal static ConfigEntry<float> supportRadius = null!;
    internal static ConfigEntry<bool> supportOnlyWeak = null!;
    internal static ConfigEntry<int> supportMaxPieces = null!;
    internal static ConfigEntry<bool> highlightChain = null!;
    internal static ConfigEntry<Color> chainColor = null!;
    internal static ConfigEntry<bool> showHeadroom = null!;
    internal static ConfigEntry<bool> showSupportSuggestions = null!;
    internal static ConfigEntry<float> suggestionMinGain = null!;
    internal static ConfigEntry<bool> collapseMarkers = null!;
    internal static ConfigEntry<float> collapseMarkerSeconds = null!;

    // 5. Smoke
    internal static ConfigEntry<bool> smokeView = null!;
    internal static ConfigEntry<bool> smokeWithHammer = null!;
    internal static ConfigEntry<float> smokeRadius = null!;
    internal static ConfigEntry<bool> smokeAllArrows = null!;
    internal static ConfigEntry<bool> smokeInHover = null!;
    internal static ConfigEntry<Color> smokeClearColor = null!;
    internal static ConfigEntry<Color> smokeStallColor = null!;
    internal static ConfigEntry<Color> smokeTrappedColor = null!;
    internal static ConfigEntry<float> smokeSimBudget = null!;

    #endregion

    private void Awake()
    {
        logger = Logger;
        // Write the config file once after all entries are bound instead of once per entry.
        Config.SaveOnConfigSet = false;

        modEnabled = config("1. General", "Enabled", true, "Turns all of Hearth Sense on or off.");
        quietFrames = config("1. General", "Wait For Quiet Frames", true,
            "Runs background checks only on frames that aren't already slow, one check per frame, waiting at most 5 seconds. " +
            "Things you ask for, like pressing the inspect key, still happen right away.");

        hoverEnabled = config("2. Hover Diagnosis", "Enabled", true,
            "Adds plain-language reasons to the hover text when a fire, bed, fermenter, beehive, smelter, workbench or crop isn't working.");
        inspectHotkey = config("2. Hover Diagnosis", "Inspect Hotkey", new KeyboardShortcut(KeyCode.F8),
            "The one Hearth Sense key. Hold it to switch the hover details on or off for good. Press it while looking at something to sense it for a while: the details and the cause show, pieces at fault glow, cover rays, smoke paths for a fire, " +
            "support colours for a build piece. It stays on that object while you step back, then fades. Press with nothing in view to check the whole area around you. Press again to stop. " +
            "With Keymaster installed, this key is registered there and rebound there instead.");
        inspectSeconds = config("2. Hover Diagnosis", "Inspect Seconds", 20f,
            new ConfigDescription("How long an inspection stays on screen before it fades.", new AcceptableValueRange<float>(3f, 300f)));
        fadeSeconds = config("2. Hover Diagnosis", "Fade Seconds", 2f,
            new ConfigDescription("How long the visuals take to fade out at the end.", new AcceptableValueRange<float>(0f, 10f)));
        alwaysShowDetails = config("2. Hover Diagnosis", "Always Show Details", false,
            "Shows Hearth Sense's lines under the hover text all the time. Off: they only show while you sense something with a short press of the key. " +
            "Holding the key switches this. Why a piece won't place is always shown.");
        visualsOnHover = config("2. Hover Diagnosis", "Visuals On Hover", false,
            "Also shows the glow, arrows and cover rays when you just look at something, without pressing the key. The text always shows on hover.");
        showFixes = config("2. Hover Diagnosis", "Show Fixes", true, "Shows a line under each problem that says how to fix it.");
        showAllGood = config("2. Hover Diagnosis", "Show When Working", false,
            "Also shows a short line when everything Hearth Sense checks is fine.");
        problemColor = config("2. Hover Diagnosis", "Problem Color", new Color(1f, 0.55f, 0.35f), "Text colour for problems.");
        fixColor = config("2. Hover Diagnosis", "Fix Color", new Color(0.85f, 0.85f, 0.75f), "Text colour for the fix under each problem.");
        goodColor = config("2. Hover Diagnosis", "Working Color", new Color(0.55f, 0.9f, 0.55f), "Text colour for the line shown when everything is fine.");
        infoColor = config("2. Hover Diagnosis", "Info Color", new Color(0.8f, 0.9f, 1f), "Text colour for neutral lines, such as support numbers.");
        highlightCulprits = config("2. Hover Diagnosis", "Highlight Pieces At Fault", true,
            "Makes the pieces causing a problem glow, such as the beam over a fire or the roof shading a crop.");
        highlightColor = config("2. Hover Diagnosis", "Highlight Color", new Color(1f, 0.25f, 0.1f), "Glow colour for pieces at fault.");
        showCoverRays = config("2. Hover Diagnosis", "Show Cover Rays", true,
            "Draws the 17 rays the game uses to measure cover. Rays that escape show where the gaps in your walls and roof are.");
        coverRaysOnlyWhenProblem = config("2. Hover Diagnosis", "Cover Rays Only On Cover Problems", true,
            "Only draws the cover rays when cover is the reason something isn't working.");
        gapRayColor = config("2. Hover Diagnosis", "Gap Ray Color", new Color(1f, 0.3f, 0.2f, 0.9f), "Colour of rays that escape through a gap.");
        coveredRayColor = config("2. Hover Diagnosis", "Covered Ray Color", new Color(0.4f, 0.9f, 0.4f, 0.35f), "Colour of rays that hit a wall or roof.");
        gapRayLength = config("2. Hover Diagnosis", "Gap Ray Length", 4f,
            new ConfigDescription("How far escaping rays are drawn, in metres. The game checks 30 m.", new AcceptableValueRange<float>(1f, 30f)));

        checkFires = config("3. What To Diagnose", "Fires And Torches", true, "Diagnose campfires, hearths, braziers and torches.");
        checkBeds = config("3. What To Diagnose", "Beds", true, "Diagnose beds.");
        leaveBedsToComfortTweaks = config("3. What To Diagnose", "Leave Beds To Comfort Tweaks", true,
            "Skips beds when Comfort Tweaks is installed, since it already shows what stops you resting.");
        checkFermenters = config("3. What To Diagnose", "Fermenters", true, "Diagnose fermenters.");
        checkBeehives = config("3. What To Diagnose", "Beehives", true, "Diagnose beehives.");
        checkSmelters = config("3. What To Diagnose", "Smelters And Windmills", true,
            "Diagnose smelters, kilns, furnaces, refineries, spinning wheels and windmills.");
        checkCraftingStations = config("3. What To Diagnose", "Crafting Stations", true, "Diagnose workbenches and other stations that need a roof or a fire.");
        checkCrops = config("3. What To Diagnose", "Crops And Saplings", true, "Diagnose planted crops and saplings.");
        checkCreatures = config("3. What To Diagnose", "Taming And Breeding", true,
            "Explain why a creature isn't taming (hungry, scared, fleeing a fire) or why tamed animals aren't breeding (crowded, no partner close, hungry).");
        checkTravel = config("3. What To Diagnose", "Portals, Carts And Ships", true,
            "Explain why a portal won't let you through or isn't linked, how heavy a cart is, and why a ship is taking damage.");
        checkRain = config("3. What To Diagnose", "Rain Damage", true,
            "Explain when a build piece is wearing down from rain because nothing roofs it, and point at the leaky piece if rain gets through.");
        checkPlacement = config("3. What To Diagnose", "Why A Piece Will Not Place", true,
            "While building, explain in plain words why the piece in your hand can't go where you're aiming.");
        checkGhost = config("3. What To Diagnose", "Check Before Placing", true,
            "While building a fire, bed, fermenter, beehive or station, check the spot first: cover, roof and biome, before you place it.");
        showBaseZone = config("3. What To Diagnose", "Base Zone And Ward When Inspecting", true,
            "When you press the inspect key on a build piece, also say whether monsters can spawn there and whether a ward covers it.");

        supportOnHover = config("4. Support", "Show Support On Hover", SupportHoverMode.WithHammer,
            "When to explain a build piece's support under the crosshair: the pieces holding it up, the weak link, room left and a fix. " +
            "WithHammer also shows it while the support colours are on.");
        supportColours = config("4. Support", "Support Colours When Inspecting", true,
            "When you inspect a build piece or the area, colours every piece around it by support, using the hammer's own colours: blue on the ground, green strong, yellow weak, red about to fall.");
        supportRadius = config("4. Support", "Support Colours Radius", 25f,
            new ConfigDescription("How far around you pieces are coloured, in metres.", new AcceptableValueRange<float>(5f, 80f)));
        supportOnlyWeak = config("4. Support", "Only Colour Weak Pieces", false, "Only colours pieces that are yellow or red.");
        supportMaxPieces = config("4. Support", "Max Coloured Pieces", 800,
            new ConfigDescription("Upper limit on pieces coloured at once, to keep big bases smooth.", new AcceptableValueRange<int>(50, 5000)));
        highlightChain = config("4. Support", "Highlight Support Chain", true,
            "Makes the pieces carrying the hovered piece glow, with the weak link in the highlight colour.");
        chainColor = config("4. Support", "Support Chain Color", new Color(0.4f, 0.7f, 1f), "Glow colour for the pieces carrying the hovered piece.");
        showHeadroom = config("4. Support", "Show Room Left", true, "Shows roughly how many more pieces like this fit above or beside it.");
        showSupportSuggestions = config("4. Support", "Suggest Fixes", true,
            "Suggests a stronger material for the weak link, or a column from the ground, using only pieces you know how to build.");
        suggestionMinGain = config("4. Support", "Suggestion Minimum Gain", 5f,
            new ConfigDescription("Only suggest a fix that adds at least this much support.", new AcceptableValueRange<float>(1f, 200f)));
        collapseMarkers = config("4. Support", "Collapse Markers", true,
            "Leaves a marker where a piece fell from lost support, saying what caused it. Pieces you remove with the hammer never get one.");
        collapseMarkerSeconds = config("4. Support", "Collapse Marker Seconds", 60f,
            new ConfigDescription("How long collapse markers stay.", new AcceptableValueRange<float>(5f, 600f)));

        smokeView = config("5. Smoke", "Smoke Paths When Inspecting", true,
            "When you inspect a fire or smelter, or the area, shows where the smoke will go, with the full puff simulation. Green leaves the building, yellow thins out, collects harmlessly, or leaves through a hole that lets rain onto a fire rain can put out, " +
            "red would pile down onto the fire and smother it, with an arrow where a vent would let it out.");
        smokeWithHammer = config("5. Smoke", "Smoke Paths With Hammer", true, "Also shows the smoke paths whenever the hammer is out, to help build chimneys.");
        smokeRadius = config("5. Smoke", "Smoke Paths Radius", 15f,
            new ConfigDescription("How far around you fires and smelters get a smoke path, in metres.", new AcceptableValueRange<float>(3f, 60f)));
        smokeSimBudget = config("5. Smoke", "Simulation Time Per Frame", 0.6f,
            new ConfigDescription("Most milliseconds per frame spent working out smoke paths. The work is spread over frames; lower keeps frames smoother, higher shows paths sooner.",
                new AcceptableValueRange<float>(0.1f, 5f)));
        smokeAllArrows = config("5. Smoke", "Arrows On Every Path", false,
            "Draws moving arrows on all five predicted paths per fire, not just the middle one.");
        smokeInHover = config("5. Smoke", "Warn About Trapped Smoke", true,
            "Adds a line to a fire's or smelter's hover text when its smoke is predicted to pile down onto it and put it out.");
        smokeClearColor = config("5. Smoke", "Clear Path Color", new Color(0.45f, 1f, 0.55f, 0.95f), "Colour for smoke that leaves the building.");
        smokeStallColor = config("5. Smoke", "Thinning Path Color", new Color(1f, 0.85f, 0.3f, 0.95f), "Colour for smoke that runs out of lift under a high roof.");
        smokeTrappedColor = config("5. Smoke", "Trapped Path Color", new Color(1f, 0.3f, 0.2f, 1f), "Colour for smoke that gets trapped, and for the vent arrow.");

        foreach (ConfigEntryBase entry in Config.Keys.Select(key => Config[key]).ToList())
        {
            switch (entry)
            {
                case ConfigEntry<bool> e: e.SettingChanged += OnSettingChanged; break;
                case ConfigEntry<Color> e: e.SettingChanged += OnSettingChanged; break;
                case ConfigEntry<float> e: e.SettingChanged += OnSettingChanged; break;
                case ConfigEntry<int> e: e.SettingChanged += OnSettingChanged; break;
                case ConfigEntry<SupportHoverMode> e: e.SettingChanged += OnSettingChanged; break;
            }
        }

        Config.SaveOnConfigSet = true;
        Config.Save();

        Hotkeys.Register(guid);

        harmony = new Harmony(guid);
        harmony.PatchAll();
        // After patching, so the first parse already lands in the translation cache.
        Localizer.Load();
    }

    private static void OnSettingChanged(object sender, EventArgs e)
    {
        Doctor.Invalidate();
        // Smoke runs are costly: only throw them away when a setting that shapes them changed,
        // not for colours or the details toggle.
        if (sender is ConfigEntryBase entry && (entry.Definition.Section == "5. Smoke" || entry == modEnabled))
        {
            SmokeView.Invalidate();
        }

        if (!modEnabled.Value || !collapseMarkers.Value)
        {
            CollapseTracker.ClearMarkers();
        }
    }

    private void Update()
    {
        BuildEvents.Flush();
        if (!modEnabled.Value || Player.m_localPlayer == null)
        {
            Doctor.Clear();
            SmokeView.Clear();
            SupportView.ResetNow();
            Inspector.Stop();
            return;
        }

        // Press: sense what you're looking at for a while, at once (no waiting to see if it's a hold).
        // Hold: switch the hover details on or off for good; the short sense the press started is dropped.
        // anyKeyDown first: on almost every frame no key went down, and the menu checks are skipped.
        if (Input.anyKeyDown && CanUseHotkeys() && Hotkeys.InspectPressed())
        {
            Inspector.Press(Player.m_localPlayer, Doctor.CurrentTarget);
            keyDownAt = Time.time;
            holding = true;
        }

        if (holding)
        {
            if (!Hotkeys.InspectHeld())
            {
                holding = false;
            }
            else if (Time.time - keyDownAt >= HoldSeconds)
            {
                holding = false;
                Inspector.Stop();
                alwaysShowDetails.Value = !alwaysShowDetails.Value;
                Player.m_localPlayer.Message(MessageHud.MessageType.TopLeft,
                    Text.T(alwaysShowDetails.Value ? "details_on" : "details_off", Hotkeys.InspectKey.ToString()));
            }
        }

        QuietFrames.BeginFrame();
        Doctor.Tick();
        SupportView.Tick(Player.m_localPlayer, Doctor.OwnHighlights);
        CollapseTracker.Tick();
        SmokeView.Tick(Player.m_localPlayer);
    }

    private const float HoldSeconds = 0.6f;
    private float keyDownAt;
    private bool holding;

    private static bool CanUseHotkeys()
    {
        return !(Chat.instance != null && Chat.instance.HasFocus()) && !Console.IsVisible() && !Menu.IsVisible() &&
               !TextInput.IsVisible() && !InventoryGui.IsVisible() && !Minimap.IsOpen() && !StoreGui.IsVisible();
    }

    internal static bool IsComfortTweaksLoaded() => Chainloader.PluginInfos.ContainsKey(ComfortTweaksGuid);

    #region ConfigOptions

    private ConfigEntry<T> config<T>(string group, string key, T value, ConfigDescription description)
    {
        // Keep entries in the order they are declared in ConfigurationManager.
        description = new ConfigDescription(description.Description, description.AcceptableValues,
            description.Tags.AddItem(new ConfigurationManagerAttributes { Order = --order }).ToArray());
        return Config.Bind(group, key, value, description);
    }

    private ConfigEntry<T> config<T>(string group, string key, T value, string description) =>
        config(group, key, value, new ConfigDescription(description));

    #endregion
}

internal enum SupportHoverMode
{
    Off,
    WithHammer,
    Always
}

// ReSharper disable once ClassNeverInstantiated.Global
internal sealed class ConfigurationManagerAttributes
{
    public int? Order;
}
