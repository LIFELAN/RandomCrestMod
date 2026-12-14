using System;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace RandomCrestMod;

[BepInAutoPlugin(id: "io.github.lifelan.randomcrestmod")]
public partial class RandomCrestModPlugin : BaseUnityPlugin
{
    internal static RandomCrestModPlugin Instance { get; private set; } = null!;

    // ---- Configurable (ConfigurationManager) ----

    /// <summary>Base shared tool budget at a bench. Each Tool Pouch level adds 25% (rounded).</summary>
    internal static ConfigEntry<int> ToolUsesPerBench = null!;

    /// <summary>When true, a random bind can resolve to the Cursed crest's refused bind.</summary>
    internal static ConfigEntry<bool> CursedBindEnabled = null!;

    /// <summary>When true, the Cross Stitch auto counter always lands instead of the 50% roll.</summary>
    internal static ConfigEntry<bool> ParryAutoCounterAlwaysSucceeds = null!;

    // ---- Feature switches (fixed) ----

    internal static readonly bool EnableRandomAttacks = true;

    internal static readonly bool EnableRandomBind = true;

    internal static readonly bool EnableRandomTools = true;

    internal static readonly bool EnableRandomSpells = true;

    internal static readonly bool EnableRandomTaunt = true;

    internal static readonly bool EnableRandomIcons = true;

    internal static readonly bool EnableCustomHudFrame = true;

    internal static readonly bool EnableCustomSaveSpool = true;

    internal static readonly bool EnableTauntShardOffer = true;

    internal static readonly bool EnableParryAutoCounter = true;

    internal static readonly bool EnableParryClashEffect = false;

    internal static readonly bool EnableParrySilkRefund = true;

    internal static readonly bool EnableSpellSilkRefund = true;

    internal static readonly bool DebugLogging = false;

    /// <summary>
    /// Temporary diagnostics for the config-swap quieting (sprint / nail charge / scene transition).
    /// Keep on while verifying the nail-charge fix; turn off before release.
    /// </summary>
    internal static readonly bool ConfigSwapDiagnostics = false;

    /// <summary>Chance (0-1) that a random bind resolves to the refused (cursed) bind.</summary>
    internal const float CursedBindChance = 0.05f;

    /// <summary>Silk shaved off every random skill cast.</summary>
    internal const int RandomSpellSilkDiscount = 1;

    internal static bool EnableCursedBind => CursedBindEnabled.Value;

    internal const float HeroHighlightAmount = 1f;

    internal const string HeroHighlightColor = "FFE0F0";

    internal const float HudFrameOffsetX = -0.84f;

    internal const float HudFrameOffsetY = 0.16f;

    internal const float HudFrameScale = 0.9125f;

    private Harmony _harmony = null!;

    private void Awake()
    {
        Instance = this;

        // All three live in one named section. The name must be non-empty: r2modman's config editor
        // discards any section whose name is empty (`sections.filter(s => s.sectionName !== "")`), so an
        // unnamed section is unmanageable there. ConfigurationManager just shows "General" as a header.
        const string section = "General";

        ToolUsesPerBench = Config.Bind(
            section,
            "ToolUsesPerBench",
            16,
            new ConfigDescription(
                "坐长椅时共享的工具基础次数；每级工具袋 +25%（四舍五入），补给免费。\n"
                + "Base shared tool budget when resting at a bench. Each Tool Pouch upgrade adds 25% (rounded). Refills are free.",
                new AcceptableValueRange<int>(1, 999)));

        CursedBindEnabled = Config.Bind(
            section,
            "CursedBind",
            true,
            "开启后，每次随机缚丝有 5% 概率变为诅咒（拒绝）缚丝。\n"
            + "When true, a random bind has a 5% chance to resolve to the Cursed crest's refused bind.");

        ParryAutoCounterAlwaysSucceeds = Config.Bind(
            section,
            "ParryAlwaysSucceed",
            false,
            "十字绣自动反击（架式自然结束、未被打中时）：false = 50% 命中，true = 必定命中。真格挡不受影响，永远反击。\n"
            + "Cross Stitch auto counter (stance expires without a hit): false = 50% to land, true = always lands. A real parry is unaffected and always counters.");

        _harmony = new Harmony(Info.Metadata.GUID);
        _harmony.PatchAll(typeof(RandomCrestModPlugin).Assembly);

        CrestService.CustomIcon = LoadEmbeddedSprite("crest_icon.png");
        CrestService.CustomSilhouette = LoadEmbeddedSprite("crest_silhouette.png");
        CrestService.CustomGlow = LoadEmbeddedSprite("crest_glow.png");

        HudFrameService.Initialize(LoadEmbeddedSprite("crest_hud_frame.png", 420f));
        SaveSlotCrestService.Normal = LoadEmbeddedSprite("crest_save_spool.png");

        RandomIconService.ToolIcon = LoadEmbeddedSprite("crest_random_tool.png", 390f);
        RandomIconService.PoisonToolIcon = LoadEmbeddedSprite("crest_random_tool_poison.png", 390f);
        RandomIconService.SpellIcon = LoadEmbeddedSprite("crest_random_spell.png", 420f);

        gameObject.AddComponent<RandomCrestRunner>();

        Logger.LogInfo($"{Info.Metadata.Name} {Info.Metadata.Version} loaded.");
    }

    /// <summary>Loads an embedded PNG as a sprite, or null when absent.</summary>
    internal static Sprite? LoadEmbeddedSprite(string fileName, float pixelsPerUnit = 100f)
    {
        try
        {
            using var stream = System.Reflection.Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("RandomCrestMod." + fileName);
            if (stream == null)
            {
                return null;
            }

            var bytes = new byte[stream.Length];
            var read = 0;
            while (read < bytes.Length)
            {
                var count = stream.Read(bytes, read, bytes.Length - read);
                if (count <= 0)
                {
                    break;
                }

                read += count;
            }

            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(bytes))
            {
                return null;
            }

            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            texture.hideFlags = HideFlags.HideAndDontSave;

            var sprite = Sprite.Create(
                texture,
                new Rect(0f, 0f, texture.width, texture.height),
                new Vector2(0.5f, 0.5f),
                pixelsPerUnit,
                0,
                SpriteMeshType.FullRect);
            sprite.name = "RandomCrest " + fileName;
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }
        catch (Exception e)
        {
            LogError("Failed to load embedded sprite " + fileName + ": " + e.Message);
            return null;
        }
    }

    internal static void Log(string message)
    {
        if (DebugLogging)
        {
            Instance.Logger.LogInfo(message);
        }
    }

    /// <summary>Diagnostic log for config-swap quieting; on while <see cref="ConfigSwapDiagnostics"/> is true.</summary>
    internal static void LogDiag(string message)
    {
        if (ConfigSwapDiagnostics)
        {
            Instance.Logger.LogInfo(message);
        }
    }

    /// <summary>Always-on info log.</summary>
    internal static void LogInfo(string message)
    {
        Instance.Logger.LogInfo(message);
    }

    internal static void LogError(string message)
    {
        Instance.Logger.LogError(message);
    }
}

/// <summary>
/// Per-frame driver. Runs the feature ticks in one fixed order and drops every config lease when the
/// hero dies or changes scene, so no feature can leave the moveset installed.
/// </summary>
internal sealed class RandomCrestRunner : MonoBehaviour
{
    private float _nextRegistration;
    private bool _running;

    internal static void ResetActions(HeroController? hero, bool keepFishingRod = false)
    {
        Attacks.Reset();
        ConfigLease.Abort(hero);
        Bind.Reset();
        Taunt.Reset();
        if (!keepFishingRod) ToolPool.ClearSpoof();
        ThrowBarrage.End(hero);
        ParryClashTrigger.Reset();
        ParrySilkRefund.Reset();
        SpellSilkRefund.Tick(null);
    }

    private void Update()
    {
        var hero = HeroController.instance;
        var cs = hero != null ? hero.cState : null;
        var running = cs != null && Gate.Crest && !cs.dead && !cs.hazardDeath
            && !cs.hazardRespawning && !cs.transitioning && !ToolPool.IsFishing(hero!);
        if (running)
        {
            Attacks.Tick(hero);
            Bind.Tick(hero);
            CursedBind.Tick(hero);
            Taunt.Tick(hero);
        }
        else if (_running || ConfigLease.IsHeld)
        {
            ResetActions(hero, keepFishingRod: ToolPool.HoldingRandomRod(hero));
        }
        _running = running;

        Tools.Tick(hero);
        SpellSilkRefund.Tick(hero);
        LifebloodSyringeService.Tick();
        ParryAutoCounterService.Tick();
        RewardLedger.Tick();
        StatuePickupService.Tick();
        // Save-load and inventory hooks register immediately. Retry only for late asset loads.
        if (Time.unscaledTime >= _nextRegistration)
        {
            _nextRegistration = Time.unscaledTime + 1f;
            CrestService.EnsureCreated();
            CrestService.EnsureUnlocked();
        }
    }

    private void LateUpdate()
    {
        // After the game's animator, so the custom HUD overlay stays on top.
        HudFrameService.Tick();
    }
}
