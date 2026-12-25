using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CUSteamDeckMod.Haptics
{
    /// <summary>
    /// Harmony hooks and per-frame state monitors for all 9 haptic gameplay events:
    /// 1. Fatigue melee swing (Sharp Buzz)
    /// 2. Medcrate lockpick jam/shake (light Sharp Buzz)
    /// 3. Total pain spike >= 10% (Heavy Thud)
    /// 4. WoundView heartbeat sync (Micro-Tick)
    /// 5. Block destruction by player (Micro-Tick)
    /// 6. Hostile creature kill (Crisp Tap)
    /// 7. Active bandage wrapping condition drain (light Swell)
    /// 8. Earthquake rumble (Rolling Rumble)
    /// 9. Explosion shockwave by distance (Rolling Rumble)
    /// </summary>
    public static class VibrationEvents
    {
        private static readonly AccessTools.FieldRef<Body, bool> BodyDidThumpRef =
            AccessTools.FieldRefAccess<Body, bool>("didThump");

        private static readonly AccessTools.FieldRef<BuildingEntity, bool> BuildingDidDestroyRef =
            AccessTools.FieldRefAccess<BuildingEntity, bool>("didDestroyRoutine");

        private static readonly AccessTools.FieldRef<GuardScript, bool> GuardDidDieRef =
            AccessTools.FieldRefAccess<GuardScript, bool>("didDie");

        private static readonly AccessTools.FieldRef<TraderScript, bool> TraderDidDeathDebuffRef =
            AccessTools.FieldRefAccess<TraderScript, bool>("didDeathMoodDebuff");

        private static readonly AccessTools.FieldRef<TraderScript, BuildingEntity> TraderBuildRef =
            AccessTools.FieldRefAccess<TraderScript, BuildingEntity>("build");

        private static readonly HashSet<int> _killedEntityIds = new HashSet<int>();

        private static int _playerAttackDepth;

        // Pain spike tracking (Body.averagePain is 0..100)
        private static bool _painInitialized;
        private static float _painBaseline;
        private static float _prevPain;
        private static float _painBaselineTimer;
        private static float _painCooldown;

        // Bandage active wrapping tracking
        private static float _bandageActionTimer;
        private static float _bandageSwellProgress;
        private static float _lastBandageCondition = -1f;

        public static void ResetForNewScene()
        {
            _killedEntityIds.Clear();
            _playerAttackDepth = 0;

            _painInitialized = false;
            _painBaseline = 0f;
            _prevPain = 0f;
            _painBaselineTimer = 0f;
            _painCooldown = 0f;

            _bandageActionTimer = 0f;
            _bandageSwellProgress = 0f;
            _lastBandageCondition = -1f;

            HapticsController.StopAll(immediate: true);
        }

        public static void Update(float unscaledDt)
        {
            if (PauseHandler.paused)
            {
                HapticsController.ClearContinuous("fatigue_exertion");
                HapticsController.ClearContinuous("lockpick_shake");
                HapticsController.ClearContinuous("bandage_swell");
                HapticsController.ClearContinuous("earthquake");
                return;
            }

            UpdateFatigueExertion();
            UpdateLockpickShake();
            UpdatePainSpike(unscaledDt);
            UpdateBandageSwell(unscaledDt);
            UpdateEarthquake();
        }

        // --- 1. Passive Fatigue Exertion (Pulsing Sharp Buzz) ---

        private static void UpdateFatigueExertion()
        {
            Body body = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            bool inCutscene = WorldGeneration.world != null && WorldGeneration.world.cutsceneActive;

            // Moodle thresholds from MoodleManager.AddAllMoodles:
            // stamina <= 15 => Totally exhausted (exertion4)
            // stamina <  35 => Highly exerted    (exertion3)
            // stamina <  50 => Exerted           (exertion2)
            // stamina <  70 => Slightly exerted  (exertion1) -> NO vibration
            if (body != null && body.alive && !inCutscene && body.stamina < 50f)
            {
                float t = Mathf.Clamp01((50f - body.stamina) / 42f);
                float pulse = 0.65f + 0.35f * Mathf.Sin(Time.unscaledTime * 11f);
                float right = Mathf.Lerp(0.16f, 0.42f, t) * pulse;
                float left = Mathf.Lerp(0.04f, 0.14f, t) * pulse;
                HapticsController.SetContinuous("fatigue_exertion", left, right);
                return;
            }

            HapticsController.ClearContinuous("fatigue_exertion");
        }

        // --- 2. Medcrate Lockpick Shake (Light Sharp Buzz) ---

        private static void UpdateLockpickShake()
        {
            if (MinigameBase.main != null &&
                MinigameBase.main.currentMinigame is LockpingMinigame lm &&
                lm.toDestroy != null &&
                lm.clickingInside)
            {
                float maxTurn = lm.MaxTurnProgress();
                if (lm.lockProgress >= maxTurn && maxTurn < 1f && lm.lockProgress < 1f)
                {
                    float buzz = (0.29f + 0.04f * Mathf.Sin(Time.unscaledTime * 95f)) * 1.25f;
                    HapticsController.SetContinuous("lockpick_shake", 0.06f * 1.25f, buzz);
                    return;
                }
            }

            HapticsController.ClearContinuous("lockpick_shake");
        }

        // --- 3. Total Pain Spike >= +10% (Heavy Thud) ---

        private static void UpdatePainSpike(float unscaledDt)
        {
            _painCooldown = Mathf.Max(0f, _painCooldown - unscaledDt);

            Body body = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            if (body == null || !body.alive)
            {
                _painInitialized = false;
                return;
            }

            float pain = Mathf.Clamp(body.averagePain, 0f, 100f);
            if (!_painInitialized)
            {
                _painInitialized = true;
                _painBaseline = pain;
                _prevPain = pain;
                _painBaselineTimer = 0f;
                return;
            }

            if (pain < _painBaseline)
            {
                _painBaseline = pain;
                _painBaselineTimer = 0f;
            }
            else if (pain <= _prevPain + 0.05f)
            {
                _painBaselineTimer += unscaledDt;
                if (_painBaselineTimer >= 0.10f)
                {
                    _painBaseline = pain;
                    _painBaselineTimer = 0f;
                }
            }
            else
            {
                _painBaselineTimer = 0f;
            }

            float delta = pain - _painBaseline;
            if (delta >= 10f && _painCooldown <= 0f)
            {
                // Amplified Heavy Thud with peak hold: +10% hits 0.96L/0.95R for 350ms (175ms hold),
                // ramping steeply to 1.00L/1.00R for 500ms (250ms hold) at +20% and above.
                float t = Mathf.Clamp01((delta - 10f) / 10f);
                float curved = Mathf.Pow(t, 0.70f);
                float left = Mathf.Lerp(0.96f, 1.00f, curved);
                float right = Mathf.Lerp(0.95f, 1.00f, curved);
                float duration = Mathf.Lerp(0.350f, 0.500f, curved);
                float hold = Mathf.Lerp(0.175f, 0.250f, curved);
                HapticsController.PlayHeavyThud(left, right, duration, tag: "pain_spike", holdSeconds: hold);
                _painCooldown = 0.35f;
                _painBaseline = pain;
                _painBaselineTimer = 0f;
            }

            _prevPain = pain;
        }

        // --- 7. Active Bandage Wrapping (Light Swell) ---

        private static void UpdateBandageSwell(float unscaledDt)
        {
            if (MinigameBase.main != null &&
                MinigameBase.main.currentMinigame is BandageMinigame bm &&
                MinigameBase.main.currentItem != null &&
                bm.holdingBandage)
            {
                float cond = MinigameBase.main.currentItem.condition;
                if (_lastBandageCondition >= 0f && cond < _lastBandageCondition - 0.00001f)
                {
                    _bandageActionTimer = 0.14f;
                }
                _lastBandageCondition = cond;

                if (_bandageActionTimer > 0f)
                {
                    _bandageActionTimer = Mathf.Max(0f, _bandageActionTimer - unscaledDt);
                    _bandageSwellProgress = Mathf.Min(1f, _bandageSwellProgress + unscaledDt * 2.2f);

                    float wave = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 14f);
                    float right = Mathf.Lerp(0.12f, 0.35f, _bandageSwellProgress) * Mathf.Lerp(0.88f, 1.0f, wave);
                    float left = Mathf.Lerp(0.05f, 0.15f, _bandageSwellProgress) * Mathf.Lerp(0.88f, 1.0f, wave);
                    HapticsController.SetContinuous("bandage_swell", left, right);
                    return;
                }
            }
            else
            {
                _lastBandageCondition = -1f;
                _bandageActionTimer = 0f;
            }

            _bandageSwellProgress = 0f;
            HapticsController.ClearContinuous("bandage_swell");
        }

        // --- 8. Earthquake (Rolling Rumble) ---

        private static void UpdateEarthquake()
        {
            WorldGeneration world = WorldGeneration.world;
            if (world != null && world.earthquakeIntensity > 0.001f)
            {
                float intensity = Mathf.Clamp01(world.earthquakeIntensity);
                float modL = 0.84f + 0.16f * Mathf.Sin(Time.unscaledTime * 27f);
                float modR = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 43f + 1.1f);
                float left = Mathf.Clamp01(intensity * 0.90f * modL * 1.2f);
                float right = Mathf.Clamp01(intensity * 0.35f * modR * 1.2f);
                HapticsController.SetContinuous("earthquake", left, right);
            }
            else
            {
                HapticsController.ClearContinuous("earthquake");
            }
        }

        // --- Harmony Hooks ---

        // Track player melee/tool attack context for block break / kill
        [HarmonyPatch(typeof(Body), nameof(Body.Attack))]
        [HarmonyPrefix]
        private static void BodyAttackPrefix(Body __instance, out bool __state)
        {
            __state = false;
            if (PlayerCamera.main == null || __instance != PlayerCamera.main.body) return;

            _playerAttackDepth++;
            __state = true;
        }

        [HarmonyPatch(typeof(Body), nameof(Body.Attack))]
        [HarmonyFinalizer]
        private static void BodyAttackFinalizer(bool __state)
        {
            if (__state && _playerAttackDepth > 0)
            {
                _playerAttackDepth--;
            }
        }

        // Track player firearm shot context for block break / hostile kill + Rolling Rumble recoil
        [HarmonyPatch(typeof(GunScript), nameof(GunScript.Fire))]
        [HarmonyPrefix]
        private static void GunFirePrefix(GunScript __instance)
        {
            _playerAttackDepth++;
            PlayGunshotRumble(__instance);
        }

        private static void PlayGunshotRumble(GunScript gun)
        {
            if (PauseHandler.paused || gun == null) return;
            if (PlayerCamera.main == null || PlayerCamera.main.body == null) return;

            float left;
            float right;
            float duration;
            float hold;

            // Standard firearm classes from GunScript.AmmoType with peak hold + fade-out
            if (gun.ammoType == GunScript.AmmoType.Shotgun)
            {
                left = 1.00f;
                right = 1.00f;
                duration = 0.460f;
                hold = 0.200f;
            }
            else if (gun.ammoType == GunScript.AmmoType.Rifle && gun.shotsPerFire <= 2)
            {
                left = 0.98f;
                right = 0.96f;
                duration = 0.310f;
                hold = 0.120f;
            }
            else if (gun.ammoType == GunScript.AmmoType.Pistol && gun.shotsPerFire <= 1)
            {
                left = 0.80f;
                right = 0.95f;
                duration = 0.200f;
                hold = 0.060f;
            }
            else
            {
                // Fallback automatic scaling for non-standard/custom firearms based on projectile count & damage
                float pelletFactor = Mathf.Clamp01((gun.shotsPerFire - 1f) / 5f);
                float dmgFactor = Mathf.Clamp01((gun.animalDamage - 20f) / 100f);
                float scale = Mathf.Clamp01(Mathf.Max(pelletFactor, dmgFactor));

                left = Mathf.Lerp(0.80f, 1.00f, scale);
                right = Mathf.Lerp(0.95f, 1.00f, scale);
                duration = Mathf.Lerp(0.200f, 0.460f, scale);
                hold = Mathf.Lerp(0.060f, 0.200f, scale);
            }

            HapticsController.PlayRollingRumble(left, right, duration, tag: "gun_fire", holdSeconds: hold);
        }

        [HarmonyPatch(typeof(GunScript), nameof(GunScript.Fire))]
        [HarmonyFinalizer]
        private static void GunFireFinalizer()
        {
            if (_playerAttackDepth > 0)
            {
                _playerAttackDepth--;
            }
        }

        // 4. WoundView Heartbeat Sync (Micro-Tick)
        [HarmonyPatch(typeof(Body), nameof(Body.HandleCirculation))]
        [HarmonyPrefix]
        private static void BodyCirculationPrefix(Body __instance, out bool __state)
        {
            __state = false;
            if (PlayerCamera.main != null && __instance == PlayerCamera.main.body)
            {
                __state = BodyDidThumpRef(__instance);
            }
        }

        [HarmonyPatch(typeof(Body), nameof(Body.HandleCirculation))]
        [HarmonyPostfix]
        private static void BodyCirculationPostfix(Body __instance, bool __state)
        {
            if (PauseHandler.paused) return;
            PlayerCamera pc = PlayerCamera.main;
            if (pc == null || __instance != pc.body) return;
            if (pc.woundView == null || !pc.woundView.activeSelf) return;
            if (!__instance.alive || __instance.inCardiacArrest) return;

            bool nowThump = BodyDidThumpRef(__instance);
            if (!__state && nowThump)
            {
                HapticsController.PlayMicroTick(0.18f, 0.62f, 0.040f, tag: "heartbeat");
            }
        }

        // 5. Block Destruction by Player (Micro-Tick)
        [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.DamageBlock),
            new[] { typeof(Vector2Int), typeof(float), typeof(bool), typeof(bool), typeof(bool) })]
        [HarmonyPrefix]
        private static void DamageBlockPrefix(WorldGeneration __instance, Vector2Int pos, out ushort __state)
        {
            __state = 0;
            if (WorldGeneration.world == __instance)
            {
                __state = __instance.GetBlock(pos);
            }
        }

        [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.DamageBlock),
            new[] { typeof(Vector2Int), typeof(float), typeof(bool), typeof(bool), typeof(bool) })]
        [HarmonyPostfix]
        private static void DamageBlockPostfix(WorldGeneration __instance, Vector2Int pos, ushort __state)
        {
            if (PauseHandler.paused || __state == 0) return;
            if (WorldGeneration.world != __instance) return;
            if (_playerAttackDepth <= 0) return;

            if (__instance.GetBlock(pos) == 0)
            {
                HapticsController.PlayMicroTick(0.15f * 1.8f, 0.30f * 1.8f, 0.022f, tag: "block_break");
            }
        }

        // 6a. Hostile Creature Death via BuildingEntity (SpiderHandler, ElderThornback, CrystalEnemy, hostile Trader)
        [HarmonyPatch(typeof(BuildingEntity), nameof(BuildingEntity.CheckDamage))]
        [HarmonyPrefix]
        private static void BuildingCheckDamagePrefix(BuildingEntity __instance)
        {
            if (PauseHandler.paused || __instance == null) return;
            if (!__instance.animal || __instance.indestructible) return;
            if (__instance.health >= 0.5f || BuildingDidDestroyRef(__instance)) return;

            if (__instance.TryGetComponent<TraderScript>(out TraderScript trader))
            {
                if (!trader.hostile && trader.reputation >= 30f) return;
            }

            if (!IsWithinPlayerCombat(__instance.transform.position)) return;

            if (_killedEntityIds.Add(__instance.GetInstanceID()))
            {
                PlayEnemyKillTap();
            }
        }

        // 6b. Hostile Trader collapse (health < 200f in TraderScript.OnWillRenderObject)
        [HarmonyPatch(typeof(TraderScript), "OnWillRenderObject")]
        [HarmonyPrefix]
        private static void TraderRenderPrefix(TraderScript __instance, out bool __state)
        {
            __state = false;
            if (__instance != null)
            {
                __state = TraderDidDeathDebuffRef(__instance);
            }
        }

        [HarmonyPatch(typeof(TraderScript), "OnWillRenderObject")]
        [HarmonyPostfix]
        private static void TraderRenderPostfix(TraderScript __instance, bool __state)
        {
            if (PauseHandler.paused || __instance == null) return;
            if (__state || !TraderDidDeathDebuffRef(__instance)) return;
            if (!__instance.hostile && __instance.reputation >= 30f) return;

            BuildingEntity bld = TraderBuildRef(__instance);
            int id = bld != null ? bld.GetInstanceID() : __instance.GetInstanceID();
            if (IsWithinPlayerCombat(__instance.transform.position) && _killedEntityIds.Add(id))
            {
                PlayEnemyKillTap();
            }
        }

        // 6c. Guard Death (GuardScript.Die)
        [HarmonyPatch(typeof(GuardScript), nameof(GuardScript.Die))]
        [HarmonyPrefix]
        private static void GuardDiePrefix(GuardScript __instance)
        {
            if (PauseHandler.paused || __instance == null) return;
            if (GuardDidDieRef(__instance)) return;

            if (__instance.hurtByPlayer || IsWithinPlayerCombat(__instance.transform.position))
            {
                PlayEnemyKillTap();
            }
        }

        private static void PlayEnemyKillTap()
        {
            HapticsController.PlayCrispTap(0.90f, 1.00f, 0.125f, tag: "enemy_kill", holdSeconds: 0.065f);
        }

        // 7b. Bandage wrap action hook (tracks active condition drain step)
        [HarmonyPatch(typeof(BandageMinigame), "DoBandageAction")]
        [HarmonyPostfix]
        private static void BandageDoActionPostfix()
        {
            if (!PauseHandler.paused)
            {
                _bandageActionTimer = 0.14f;
            }
        }

        // 9. Explosion Shockwave by Distance (Rolling Rumble)
        [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.CreateExplosion))]
        [HarmonyPostfix]
        private static void CreateExplosionPostfix(ExplosionParams param)
        {
            if (PauseHandler.paused || param == null) return;
            Body body = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            if (body == null) return;

            float dist = Vector2.Distance(param.position, body.transform.position);
            float maxRange = Mathf.Max(param.range * 2.75f, 15f);
            if (dist > maxRange) return;

            float closeness = Mathf.Clamp01(1f - dist / maxRange);
            float shaped = Mathf.Pow(closeness, 0.55f);
            float left = Mathf.Clamp01(Mathf.Lerp(0.25f, 1.00f, shaped) * 1.5f);
            float right = Mathf.Clamp01(Mathf.Lerp(0.10f, 0.45f, shaped) * 1.5f);
            float duration = Mathf.Lerp(0.440f, 0.650f, shaped);
            HapticsController.PlayRollingRumble(left, right, duration);
        }

        private static bool IsWithinPlayerCombat(Vector3 pos)
        {
            if (_playerAttackDepth > 0) return true;
            Body body = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            if (body == null) return false;
            return Vector2.Distance(pos, body.transform.position) <= 32f;
        }
    }
}
