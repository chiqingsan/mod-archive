using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DaveQoLPack;

[BepInPlugin(Id, DisplayName, "0.3.108")]
public sealed class Plugin : BasePlugin
{
    internal const string Id = "local.dave.qol";
    internal const string DisplayName = "Dave QoL Pack";
    internal static Plugin Instance { get; private set; } = null!;
    internal Settings Options { get; private set; } = null!;
    internal static bool HasInstallFailure { get; private set; }

    public override void Load()
    {
        Instance = this;
        Options = new Settings(Config);
        // Patches stay installed for the whole session; every feature checks its own option before acting,
        // so a switch in the panel takes effect immediately.

        Install("DiveProgress", DiveProgress.Install);
        Install("HarvestBonus", HarvestBonus.Install);
        Install("FishCapture", FishCapture.Install);
        Install("InstantCrabTraps", InstantCrabTraps.Install);
        Install("FishSchools", FishSchools.Install);
        Install("RecipeUpgrade", RecipeUpgrade.Install);
        Install("MealTrash", MealTrash.Install);
        Install("NativeButtons", NativeButtons.Install);
        Install("AmmoOverflow", AmmoOverflow.Install);
        Install("SwimSpeed", SwimSpeed.Install);
        Install("JungleTime", JungleTime.Install);
        Install("JungleFilterRecovery", JungleFilterRecovery.Install);
        Install("BeetleBattleHint", BeetleBattleHint.Install);
        Install("Diagnostics", Diagnostics.Install);
        Install("FishHealth", FishHealth.Install);
        Install("AutoPickup", AutoPickup.Install);
        AddComponent<Overlay>();
    }

    private void Install(string name, System.Action<Harmony> install)
    {
        var harmony = new Harmony($"{Id}.{name}");
        try
        {
            install(harmony);
        }
        catch (Exception error)
        {
            harmony.UnpatchSelf();
            HasInstallFailure = true;
            Log.LogError($"Disabled {name}: {error}");
        }
    }
}

internal sealed class Settings
{
    internal readonly ConfigEntry<string> MenuKey;
    internal readonly ConfigEntry<bool> AutoPickup, HarvestBonus, HealthBars;
    internal readonly ConfigEntry<float> PickupRadius, HealthRange, HealthSeconds;
    internal readonly ConfigEntry<int> HealthLimit, HealthRefreshFps;
    internal readonly ConfigEntry<bool> Fishing, CatchNotice, Cargo, RecipeUpgrade;
    internal readonly ConfigEntry<bool> InstantCrabTraps;
    internal readonly ConfigEntry<bool> AutoSupply, NoMealTrash;
    internal readonly ConfigEntry<int> PlusOneAt, MaxStarsAt, CargoCap;
    internal readonly ConfigEntry<bool> FishSchoolVariety;
    internal readonly ConfigEntry<bool> FishSchoolNotice;
    internal readonly ConfigEntry<int> VisitingSchoolChance, ExtraSchoolChance;
    internal readonly ConfigEntry<float> CargoPerDive;
    internal readonly ConfigEntry<bool> AmmoOverflow;
    internal readonly ConfigEntry<bool> Swim;
    internal readonly ConfigEntry<int> SwimPerDive;
    internal readonly ConfigEntry<int> SwimCap;
    internal readonly ConfigEntry<int> JungleTimeExtension;
    internal readonly ConfigEntry<bool> JungleFilterRecovery, BeetleBattleHint;
    internal readonly ConfigEntry<bool> DiveProbe;

    internal Settings(ConfigFile config)
    {
        var text = SettingsText.For(Application.systemLanguage);
        MenuKey = config.Bind("Controls", "MenuKey", "F6");
        AutoPickup = config.Bind("Pickup", "Enabled", true);
        PickupRadius = config.Bind("Pickup", "Radius", 1.3f,
            new ConfigDescription(text["HelpGameUnits"], new AcceptableValueRange<float>(0.5f, 2f)));
        HarvestBonus = config.Bind("Pickup", "HarvestBonusEnabled", false);
        HealthBars = config.Bind("HealthBars", "Enabled", true);
        HealthRange = config.Bind("HealthBars", "Range", 5f,
            new ConfigDescription(text["HelpGameUnits"], new AcceptableValueRange<float>(1f, 30f)));
        HealthSeconds = config.Bind("HealthBars", "Seconds", 8f,
            new ConfigDescription(text["HelpHealthDuration"], new AcceptableValueRange<float>(1f, 60f)));
        HealthRefreshFps = config.Bind("HealthBars", "RefreshFps", 60,
            new ConfigDescription("", new AcceptableValueRange<int>(5, 60)));
        HealthLimit = config.Bind("HealthBars", "VisibleLimit", 8,
            new ConfigDescription(text["HelpHealthLimit"], new AcceptableValueRange<int>(1, 12)));


        Fishing = config.Bind("Fishing", "Enabled", true);
        InstantCrabTraps = config.Bind("CrabTraps", "InstantCompletion", false);
        CatchNotice = config.Bind("Fishing", "ProgressNotice", true);
        PlusOneAt = config.Bind("Fishing", "PlusOneAfter", 8,
            new ConfigDescription(text["HelpPlusOne"], new AcceptableValueRange<int>(1, 99)));
        MaxStarsAt = config.Bind("Fishing", "ThreeStarsAfter", 24,
            new ConfigDescription(text["HelpMaxStars"], new AcceptableValueRange<int>(2, 100)));
        if (MaxStarsAt.Value <= PlusOneAt.Value)
            MaxStarsAt.Value = PlusOneAt.Value + 1;
        FishSchoolVariety = config.Bind("FishSchools", "Enabled", false);
        FishSchoolNotice = config.Bind("FishSchools", "ShowNotice", true);
        VisitingSchoolChance = config.Bind("FishSchools", "VisitingSchoolChance", 10,
            new ConfigDescription("", new AcceptableValueRange<int>(0, 50)));
        ExtraSchoolChance = config.Bind("FishSchools", "ExtraSchoolChance", 35,
            new ConfigDescription("", new AcceptableValueRange<int>(0, 100)));
        Cargo = config.Bind("Cargo", "Enabled", true);
        CargoPerDive = config.Bind("Cargo", "KgPerDive", 2f,
            new ConfigDescription(text["HelpCargoGain"], new AcceptableValueRange<float>(0.1f, 10f)));
        CargoCap = config.Bind("Cargo", "MaximumPercent", ProgressStore.DefaultCargoPercent,
            new ConfigDescription(text["HelpCargoLimit"],
                new AcceptableValueRange<int>(ProgressStore.MinimumCargoPercent, ProgressStore.MaximumCargoPercent)));
        RecipeUpgrade = config.Bind("Restaurant", "QuickUpgrade", true);
        AutoSupply = config.Bind("Restaurant", "QuickAutoSupply", true);
        NoMealTrash = config.Bind("Restaurant", "NoMealTrash", false);
        AmmoOverflow = config.Bind("Ammo", "OverflowEnabled", false);
        Swim = config.Bind("Swim", "Enabled", true);
        SwimPerDive = config.Bind("Swim", "PercentPerDive", 1,
            new ConfigDescription("", new AcceptableValueRange<int>(1, 5)));
        SwimCap = config.Bind("Swim", "MaximumPercent", 50,
            new ConfigDescription("", new AcceptableValueRange<int>(0, 100)));
        JungleTimeExtension = config.Bind("Jungle", "TimeExtensionPercent", 30,
            new ConfigDescription("", new AcceptableValueRange<int>(0, 100)));
        JungleFilterRecovery = config.Bind("Jungle", "IdleFilterRecovery", false, text["JungleFilterScope"]);
        BeetleBattleHint = config.Bind("Jungle", "BeetleBattleHint", false);

        DiveProbe = config.Bind("Diagnostics", "DiveProbe", false);
    }
}

public sealed class Overlay : MonoBehaviour
{
    private bool open;
    private bool rebind;
    private bool settingsChanged;
    private bool previousSaveOnSet;
    private bool waitForShortcutRelease;
    private bool shownInstallFailure;
    private SettingsPanel panel;
    private SettingsText panelText;
    private KeyCode key = KeyCode.F6;
    private EventModifiers modifiers;
    private EventSystem eventSystem;
    private bool eventSystemEnabled;
    private bool inputTaken;
    private bool cursorVisible;
    private CursorLockMode cursorLock;
    private const EventModifiers Chord = EventModifiers.Control | EventModifiers.Alt | EventModifiers.Shift;

    public Overlay(IntPtr pointer) : base(pointer) { }

    internal static bool IsOpen { get; private set; }

    public void Awake()
    {
        var plugin = Plugin.Instance;
        plugin.Config.SettingChanged += MarkSettingsChanged;
        ReadShortcut();
    }

    private void ReadShortcut()
    {
        key = KeyCode.F6;
        modifiers = 0;
        var parts = Plugin.Instance.Options.MenuKey.Value.Split('+');
        if (Enum.TryParse(parts[^1], out KeyCode configured) && configured != KeyCode.None)
            key = configured;
        foreach (var part in parts[..^1])
            if (Enum.TryParse(part, out EventModifiers value))
                modifiers |= value & Chord;
    }

    public void Update()
    {
        if (waitForShortcutRelease)
            waitForShortcutRelease = Input.GetKey(key);
        else if (!rebind && Input.GetKeyDown(key) && ReadModifiers() == modifiers)
            SetOpen(!open);
        if (inputTaken && !open)
            ReleaseInput();
        if (open && !eventSystem)
            TakeCurrentEventSystem();

        FishHealth.UpdateBars();
        NativeButtons.Update();
        DiveProgress.Update();
        RecipeUpgrade.Update();
        Diagnostics.Update();
        if (!open)
            AutoPickup.Update();
    }

    public void OnGUI()
    {
        bool showBeetleHint = !open && BeetleBattleHint.HasHint;
        if (!open && !FishHealth.HasBars && !NoticeBar.IsVisible && !showBeetleHint)
            return;
        bool repaint = Event.current.type == EventType.Repaint;
        if (repaint)
            FishHealth.Draw();
        if (open)
            DrawSettings();
        if (repaint && showBeetleHint)
            BeetleBattleHint.Draw();
        if (repaint)
            NoticeBar.Draw();
    }

    private void DrawSettings()
    {

        var plugin = Plugin.Instance;
        var input = Event.current;
        var eventType = input.type;
        if (input.type == EventType.KeyDown && input.keyCode == KeyCode.Escape && !rebind)
        {
            SetOpen(false);
            input.Use();
            return;
        }
        if (rebind && input.type == EventType.KeyDown && input.keyCode != KeyCode.None)
        {
            if (input.keyCode == KeyCode.Escape)
                rebind = false;
            else if (input.keyCode is not (KeyCode.LeftControl or KeyCode.RightControl or
                KeyCode.LeftAlt or KeyCode.RightAlt or KeyCode.LeftShift or KeyCode.RightShift))
            {
                key = input.keyCode;
                modifiers = input.modifiers & Chord;
                var parts = new List<string>(4);
                if ((modifiers & EventModifiers.Control) != 0) parts.Add("Control");
                if ((modifiers & EventModifiers.Alt) != 0) parts.Add("Alt");
                if ((modifiers & EventModifiers.Shift) != 0) parts.Add("Shift");
                parts.Add(key.ToString());
                plugin.Options.MenuKey.Value = string.Join("+", parts);
                rebind = false;
                waitForShortcutRelease = true;
            }
            input.Use();
        }

        panel ??= new SettingsPanel();
        panel.SetText(panelText);
        switch (panel.Draw(plugin.Options, rebind))
        {
            case SettingsPanel.Action.Close:
                SetOpen(false);
                break;
            case SettingsPanel.Action.Rebind:
                rebind = !rebind;
                break;
            case SettingsPanel.Action.CancelRebind:
                rebind = false;
                break;
            case SettingsPanel.Action.UpgradeAll:
                RecipeUpgrade.Start(panelText);
                break;
            case SettingsPanel.Action.EnableSupply:
                NoticeBar.Show(AutoSupply.Apply(panelText));
                break;
            case SettingsPanel.Action.RestoreDefaults:
                foreach (var entry in plugin.Config.Values)
                    entry.BoxedValue = entry.DefaultValue;
                ReadShortcut();
                waitForShortcutRelease = Input.GetKey(key);
                rebind = false;
                NoticeBar.Show(panelText["DefaultsRestored"]);
                break;
        }
        if (eventType is EventType.MouseUp or EventType.KeyDown)
            SaveSettings();
    }

    public void OnDestroy()
    {
        Plugin.Instance.Config.SettingChanged -= MarkSettingsChanged;
        if (open)
            SetOpen(false);
        panel?.Dispose();
    }

    public void OnApplicationFocus(bool focused)
    {
        if (!focused)
        {
            panel?.CancelPointer();
            rebind = false;
        }
    }

    private void SetOpen(bool value)
    {
        if (open == value)
            return;
        var config = Plugin.Instance.Config;
        if (value)
        {
            panelText = SettingsText.ForGame();
            if (Plugin.HasInstallFailure && !shownInstallFailure)
            {
                shownInstallFailure = true;
                NoticeBar.Show(panelText["FeaturesUnavailable"]);
            }
            previousSaveOnSet = config.SaveOnConfigSet;
            config.SaveOnConfigSet = false;
            TakeInput();
        }
        else
        {
            ReleaseInput();
            config.SaveOnConfigSet = previousSaveOnSet;
            rebind = false;
            SaveSettings();
            panel?.CancelPointer();
        }
        IsOpen = open = value;
    }

    // The panel is IMGUI on top of a uGUI game: IMGUI event consumption alone does not stop the
    // EventSystem or the cursor, so take both over while the panel is open and restore on close.
    private void TakeInput()
    {
        cursorVisible = Cursor.visible;
        cursorLock = Cursor.lockState;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        inputTaken = true;
        TakeCurrentEventSystem();
    }

    private void TakeCurrentEventSystem()
    {
        var current = EventSystem.current;
        if (!current)
            return;
        eventSystem = current;
        eventSystemEnabled = eventSystem.enabled;
        eventSystem.enabled = false;
    }

    private void ReleaseInput()
    {
        inputTaken = false;
        Cursor.visible = cursorVisible;
        Cursor.lockState = cursorLock;
        if (eventSystem)
            eventSystem.enabled = eventSystemEnabled;
        eventSystem = null;
    }

    [HideFromIl2Cpp]
    private void MarkSettingsChanged(object sender, SettingChangedEventArgs args)
    {
        var options = Plugin.Instance.Options;
        if (args.ChangedSetting == options.AutoSupply || args.ChangedSetting == options.RecipeUpgrade)
            NativeButtons.SettingsChanged();
        if (open)
        {
            settingsChanged = true;
        }
    }

    private void SaveSettings()
    {
        if (!settingsChanged)
            return;
        Plugin.Instance.Config.Save();
        settingsChanged = false;
    }

    private static EventModifiers ReadModifiers()
    {
        EventModifiers value = 0;
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) value |= EventModifiers.Control;
        if (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) value |= EventModifiers.Alt;
        if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) value |= EventModifiers.Shift;
        return value;
    }

}








































































































