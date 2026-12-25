using System;
using System.IO;
using TwoPixels.BackroomCleaner;
using TwoPixels.Player;
using TwoPixels.Services.Steam;
using TwoPixels.UserInterfaces;
using TwoPixels.UserInterfaces.HUD;
using TwoPixels.Utilities;
using UnityEngine;

namespace PlayroomsCoop;

// Opens the host's world in a hidden, temporary save slot. The guest's saves aren't touched.
internal static class WorldCopy
{
    private const int OwnerSlot = 99; // event runs use 100 + this, so it has to be below 100
    private const string LastSlotKey = "LastSaveSlot", LastEventKey = "LastSlotEvent_";
    private const float CheckInterval = 0.5f;

    private static float _nextCheck;
    private static MainMenuCanvas _menu;
    private static WorldParcel _next;
    private static int _runSlot = -1;
    private static bool _entering;
    private static bool _exit;
    private static bool? _wasSilent; // the achievement setting before
    private static bool _dirty = true;

    // In an event run, not in the menu or on a loading screen
    public static bool InWorld { get; private set; }

    public static bool InMenu { get; private set; }

    public static bool Entering => _next != null || _entering;

    // Whether the open world is a copy
    public static bool IsCopy => _runSlot >= 0 && Helper is { } helper && (helper.ActiveSlot == _runSlot || helper.ActiveSlot == OwnerSlot);

    private static TwoPixelsEasyAutoSaveHelper Helper
    {
        get
        {
            var helper = TwoPixelsEasyAutoSaveHelper.Instance;
            return helper == null ? null : helper;
        }
    }

    public static void Tick()
    {
        if (Time.unscaledTime < _nextCheck) return;
        _nextCheck = Time.unscaledTime + CheckInterval;

        if (_menu == null) _menu = UnityEngine.Object.FindAnyObjectByType<MainMenuCanvas>();
        var switching = RunSwitch.IsActive; // until everything is loaded, and in the menu
        InMenu = _menu != null && _menu._isRegistered && _menu._view != null && !_menu._isStarting;
        var playing = _menu == null && !switching && Helper is { HasActiveSlot: true } && PersistentPlayer.Instance != null;
        InWorld = playing && SeasonalEvent.IsEventRun;

        if (playing)
        {
            _entering = false;
            if (_exit)
            {
                _exit = false;
                GameManager.Instance.ReturnToMainMenu();
            }
        }

        if (!InMenu) return;
        _exit = false;
        _entering = false;
        if (_next != null) Open();
        else CleanUp();
    }

    // Packs the current world without saving it
    public static WorldParcel ReadNow(int era)
    {
        var settings = Helper.SaveSettings;
        ES3.CacheFile(settings);
        var cache = TwoPixelsEasyAutoSaveHelper.GetCacheSettings(settings);
        foreach (var handler in Helper.OnAutoSave.GetInvocationList())
        {
            if (handler.Target?.TryCast<SaveIndicator>() != null) continue; // would show the saving icon
            handler.Cast<Il2CppSystem.Action<ES3Settings>>().Invoke(cache);
        }

        var parcel = Describe(era, ES3.LoadRawBytes(cache));
        parcel.Now = true;
        var profile = Path.Combine(Folder, SeasonalProfile.FileName(SeasonalEvent.OwnerSlot));
        if (File.Exists(profile)) parcel.Profile = File.ReadAllBytes(profile);
        var home = SeasonalEventHome._statistics ?? GameManager.Instance.GetSlotStatistics(SeasonalEvent.OwnerSlot);
        if (home == null) return parcel;
        foreach (var pair in home) parcel.Home[pair.Key] = pair.Value;
        return parcel;
    }

    // Packs the last save
    public static WorldParcel ReadLastSave(int era) => Describe(era, File.ReadAllBytes(Helper.SaveSettings.FullPath));

    // Opens it once the player is in the main menu
    public static void Enter(WorldParcel parcel) => _next = parcel;

    // Opens a copy of the player's own world, for testing alone
    public static void TryAlone()
    {
        Enter(WorldParcel.Unpack(ReadNow(0).Pack()));
        GameManager.Instance.ReturnToMainMenu();
    }

    // Back to the main menu, after loading if needed
    public static void Exit()
    {
        _next = null;
        _exit = _entering || IsCopy && !InMenu;
        _nextCheck = 0f;
    }

    // Replaces the copy's save, which is loaded after a death
    public static void WriteSave(WorldParcel parcel) =>
        File.WriteAllBytes(TwoPixelsEasyAutoSaveHelper.GetSlotSettings(_runSlot).FullPath, parcel.Save);

    public static void ReloadSave() => Helper.RestoreLastSave();

    // Returns false for the player's own runs
    public static bool Start(MainMenuCanvas menu, int slot)
    {
        if (slot != OwnerSlot || _next == null) return false;
        var parcel = _next;
        _next = null;
        try
        {
            if (!StartRun(parcel)) throw new InvalidOperationException("the game refused to start it");
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"[world] can't open the copy: {e}");
            CoopNet.Instance.Say("Can't open the host's world, see BepInEx\\LogOutput.log");
            _entering = false;
            menu.AbortStart();
        }

        return true;
    }

    private static string Folder => Application.persistentDataPath;

    private static WorldParcel Describe(int era, byte[] save) =>
        new() { Era = era, EventId = SeasonalEvent.Active.EventId, Mode = (int)GameMode.Current, Save = save };

    private static void Open()
    {
        _entering = true;
        InMenu = false;
        _menu.StartGame(OwnerSlot, false, (GameModeType)_next.Mode); // shows the loading screen, then calls Start
    }

    private static bool StartRun(WorldParcel parcel)
    {
        SeasonalEventDefinition definition = null;
        foreach (var known in SeasonalEventAccess.FindAllDefinitions())
            if (known.EventId == parcel.EventId) definition = known;
        if (definition == null) throw new InvalidOperationException($"this game has no event \"{parcel.EventId}\"");

        _runSlot = definition.SaveSlotFor(OwnerSlot);
        _dirty = true;
        WriteSave(parcel);
        File.WriteAllBytes(Path.Combine(Folder, SeasonalProfile.FileName(OwnerSlot)), parcel.Profile);
        if (SeasonalProfile.Slot == OwnerSlot) SeasonalProfile.Slot = 0; // or it keeps the last copy's profile
        _wasSilent ??= SteamService.SuppressAchievements;
        SteamService.SuppressAchievements = true;

        // The game only accepts the menu's slots, and remembers the last one for "Continue"
        var game = GameManager.Instance;
        var slots = game.saveSlotAmount;
        var lastSlot = PlayerPrefs.GetInt(LastSlotKey, -1);
        game.saveSlotAmount = OwnerSlot + 1;
        try
        {
            if (!SeasonalEventAccess.StartRun(definition, OwnerSlot, false, (GameModeType)parcel.Mode)) return false;
        }
        finally
        {
            game.saveSlotAmount = slots;
            if (lastSlot >= 0) PlayerPrefs.SetInt(LastSlotKey, lastSlot);
            else PlayerPrefs.DeleteKey(LastSlotKey);
            PlayerPrefs.DeleteKey(LastEventKey + OwnerSlot);
            PlayerPrefs.Save();
        }

        var home = new Il2CppSystem.Collections.Generic.Dictionary<string, int>();
        foreach (var (key, value) in parcel.Home) home.Add(key, value);
        SeasonalEventHome._statistics = home;
        SeasonalEventHome._slot = OwnerSlot;
        Plugin.Logger.LogInfo($"[world] opening a copy of the host's world in slot {_runSlot}, era {parcel.Era}");
        return true;
    }

    // Also deletes files left by a crash. Only this mod uses these slots.
    private static void CleanUp()
    {
        if (_wasSilent.HasValue) SteamService.SuppressAchievements = _wasSilent.Value;
        _wasSilent = null;
        if (!_dirty) return;
        _dirty = false;
        foreach (var pattern in new[] { $"SaveFile_{OwnerSlot}.es3*", $"SaveFile_{OwnerSlot + 100}.es3*", $"Profile_{OwnerSlot}.es3*" })
        {
            foreach (var file in Directory.GetFiles(Folder, pattern))
            {
                File.Delete(file);
                Plugin.Logger.LogInfo($"[world] deleted {Path.GetFileName(file)}");
            }
        }
    }
}
