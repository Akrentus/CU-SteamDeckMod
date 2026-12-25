using BepInEx;
using BepInEx.Logging;
using CUSteamDeckMod.CameraControl;
using CUSteamDeckMod.Haptics;
using CUSteamDeckMod.Input;
using CUSteamDeckMod.UI;
using HarmonyLib;
using UnityEngine;

namespace CUSteamDeckMod
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.uventus.cu.steamdeckmod";
        public const string PluginName = "CU Steam Deck Controls";
        public const string PluginVersion = "1.0.6";

        internal static ManualLogSource Log;
        private Harmony _harmony;
        private GameObject _controllerObj;

        private void Awake()
        {
            Log = Logger;
            ModConfig.Init(Config);
            CameraZoomController.Init();
            HapticsController.Init();

            _harmony = new Harmony(PluginGuid);
            _harmony.PatchAll(typeof(InputHooks));
            _harmony.PatchAll(typeof(CameraZoomController));
            _harmony.PatchAll(typeof(SettingsTabController));
            _harmony.PatchAll(typeof(VibrationEvents));
            CameraZoomController.ApplyOptionalPatches(_harmony);

            _controllerObj = new GameObject("CUSteamDeckController");
            _controllerObj.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(_controllerObj);
            _controllerObj.AddComponent<SteamDeckController>();

            Log.LogInfo($"{PluginName} v{PluginVersion} loaded.");
        }

        private void OnDestroy()
        {
            HapticsController.StopAll(immediate: true, markQuitting: true);
            _harmony?.UnpatchSelf();
            if (_controllerObj != null)
            {
                Destroy(_controllerObj);
            }
        }
    }
}
