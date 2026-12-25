using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using PlayroomsCoop.Diagnostics;

namespace PlayroomsCoop;

[BepInPlugin(Id, "Playrooms Coop", "0.16.0")]
public class Plugin : BasePlugin
{
    private const string Id = "playrooms.coop";

    internal static ManualLogSource Logger;
    internal static Settings Settings;

    public override void Load()
    {
        Logger = Log;
        Settings = new Settings(Config);
        InstallHooks();
        try
        {
            AddComponent<CoopNet>();
            AddComponent<CoopMenu>();
            if (Settings.LogGameEvents) AddComponent<GameProbe>();
        }
        catch (Exception e)
        {
            Log.LogError($"component injection FAILED: {e}");
        }
    }

    // One by one, so a broken hook doesn't stop the others
    private void InstallHooks()
    {
        var harmony = new Harmony(Id);
        var installed = 0;
        foreach (var hook in FindHooks())
        {
            try
            {
                harmony.CreateClassProcessor(hook).Patch();
                installed++;
            }
            catch (Exception e)
            {
                Log.LogError($"hook FAILED: {hook.Name}: {e}");
            }
        }

        Log.LogInfo($"{installed} hooks installed");
    }

    private static IEnumerable<Type> FindHooks() => typeof(Plugin).Assembly.GetTypes()
        .Where(x => x.IsDefined(typeof(HarmonyPatch), false))
        .Where(x => Settings.LogGameEvents || x.Namespace != typeof(GameProbe).Namespace);
}
