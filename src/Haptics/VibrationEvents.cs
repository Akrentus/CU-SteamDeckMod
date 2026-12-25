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
        private static int _gunContextDepth;

        // Pain spike tracking (Body.averagePain is 0..100)
        private static bool _painInitialized;
        private static float _painBaseline;
        private static float _prevPain;
        private static float _painBaselineTimer;
        private static float _painCooldown;

        // Hard impact cooldown
        private static float _impactCooldown;

        // Bandage active wrapping tracking
        private static float _bandageActionTimer;
        private static float _bandageSwellProgress;
        private static float _lastBandageCondition = -1f;

        // LastStandSequence tracking
        private static bool _lastStandActive;
        private static float _lastStandTimer;
        private static float _lastStandBeatTimer;

        // Radiation Geiger micro-tick tracking
        private static float _radiationTickTimer;

        public static void ResetForNewScene()
        {
            _killedEntityIds.Clear();
            _playerAttackDepth = 0;
            _gunContextDepth = 0;

            _painInitialized = false;
            _painBaseline = 0f;
            _prevPain = 0f;
            _painBaselineTimer = 0f;
            _painCooldown = 0f;

            _impactCooldown = 0f;

            _bandageActionTimer = 0f;
            _bandageSwellProgress = 0f;
            _lastBandageCondition = -1f;

            _lastStandActive = false;
            _lastStandTimer = 0f;
            _lastStandBeatTimer = 0f;

            _radiationTickTimer = 0f;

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
                HapticsController.ClearContinuous("last_stand_rumble");
                return;
            }

            _impactCooldown = Mathf.Max(0f, _impactCooldown - unscaledDt);

            UpdateFatigueExertion();
            UpdateLockpickShake();
            UpdatePainSpike(unscaledDt);
            UpdateBandageSwell(unscaledDt);
            UpdateEarthquake();
            UpdateLastStand(unscaledDt);
            UpdateRadiation(unscaledDt);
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

        // --- 10. LastStandSequence (Rising Heartbeat + Low Rumble) ---

        private static void UpdateLastStand(float unscaledDt)
        {
            if (!_lastStandActive)
            {
                HapticsController.ClearContinuous("last_stand_rumble");
                return;
            }

            PlayerCamera pc = PlayerCamera.main;
            Body body = pc != null ? pc.body : null;
            bool panelActive = pc != null && pc.lastStandPanel != null && pc.lastStandPanel.activeSelf;

            if (pc == null || body == null || !body.alive || (_lastStandTimer > 0.25f && !panelActive))
            {
                _lastStandActive = false;
                _lastStandTimer = 0f;
                _lastStandBeatTimer = 0f;
                HapticsController.ClearContinuous("last_stand_rumble");
                return;
            }

            _lastStandTimer += unscaledDt;

            // Main climax lasts ~6.7s, then fades down smoothly while the panel fades out
            if (_lastStandTimer <= 6.7f)
            {
                float progress = Mathf.Clamp01(_lastStandTimer / 6.7f);
                float droneBoost = _lastStandTimer > 2.0f
                    ? (0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 31f))
                    : 0.7f;
                float rumbleL = Mathf.Lerp(0.14f, 0.72f, progress) * droneBoost;
                float rumbleR = Mathf.Lerp(0.04f, 0.28f, progress) * droneBoost;
                HapticsController.SetContinuous("last_stand_rumble", rumbleL, rumbleR);

                _lastStandBeatTimer -= unscaledDt;
                if (_lastStandBeatTimer <= 0f)
                {
                    float beatL = Mathf.Lerp(0.45f, 0.94f, progress);
                    float beatR = Mathf.Lerp(0.50f, 0.90f, progress);
                    HapticsController.PlayPulse(beatL, beatR, 0.055f, HapticEnvelope.SharpDecay, tag: "last_stand_beat_1", replaceExisting: true);
                    HapticsController.PlayPulse(beatL * 0.72f, beatR * 0.78f, 0.045f, HapticEnvelope.SharpDecay, tag: "last_stand_beat_2", replaceExisting: true, delaySeconds: 0.11f);
                    _lastStandBeatTimer = Mathf.Lerp(0.95f, 0.42f, progress);
                }
            }
            else
            {
                float fadeT = Mathf.Clamp01((_lastStandTimer - 6.7f) / 3.5f);
                float fade = 1f - fadeT;
                HapticsController.SetContinuous("last_stand_rumble", 0.55f * fade, 0.20f * fade);
            }
        }

        // --- 11. Radiation Geiger Counter (Sporadic Micro-Ticks) ---

        private static void UpdateRadiation(float unscaledDt)
        {
            PlayerCamera pc = PlayerCamera.main;
            Body body = pc != null ? pc.body : null;
            if (pc == null || body == null || !body.alive || WorldGeneration.unchipped)
            {
                _radiationTickTimer = 0f;
                return;
            }

            float intensity = pc.irradiateIntensity;
            if (intensity <= 0.01f)
            {
                _radiationTickTimer = 0f;
                return;
            }

            _radiationTickTimer -= unscaledDt;
            if (_radiationTickTimer <= 0f)
            {
                float norm = Mathf.Clamp01(intensity);
                float left = Mathf.Lerp(0.0f, 0.05f, norm);
                float right = Mathf.Lerp(0.14f, 0.28f, norm);
                float duration = Mathf.Lerp(0.012f, 0.016f, norm);
                HapticsController.PlayMicroTick(left, right, duration, tag: "radiation_tick");

                // Sporadic Geiger-like interval scaling with radiation intensity, keeping a >= 60ms click floor
                float minInterval = Mathf.Lerp(0.24f, 0.06f, norm);
                float maxInterval = Mathf.Lerp(0.68f, 0.17f, norm);
                _radiationTickTimer = Mathf.Max(0.06f, UnityEngine.Random.Range(minInterval, maxInterval));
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
            _gunContextDepth++;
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
            if (_gunContextDepth > 0)
            {
                _gunContextDepth--;
            }
        }

        // Track GunScript.Update context so "gunjam" triggers only from gun logic
        [HarmonyPatch(typeof(GunScript), "Update")]
        [HarmonyPrefix]
        private static void GunUpdatePrefix()
        {
            _gunContextDepth++;
        }

        [HarmonyPatch(typeof(GunScript), "Update")]
        [HarmonyFinalizer]
        private static void GunUpdateFinalizer()
        {
            if (_gunContextDepth > 0)
            {
                _gunContextDepth--;
            }
        }

        // 12. Gun Jam ("gunjam" sound trigger in GunScript.Update / GunScript.Fire -> dry double-thud stutter)
        [HarmonyPatch(typeof(Sound), nameof(Sound.Play),
            new[] { typeof(string), typeof(Vector2), typeof(bool), typeof(bool), typeof(Transform), typeof(float), typeof(float), typeof(bool), typeof(bool) })]
        [HarmonyPrefix]
        private static void SoundPlayStringPrefix(string clip)
        {
            if (PauseHandler.paused || _gunContextDepth <= 0) return;
            if (clip == "gunjam")
            {
                HapticsController.PlayPulse(0.55f, 0.85f, 0.045f, HapticEnvelope.SharpDecay, tag: "gun_jam_1", replaceExisting: true);
                HapticsController.PlayPulse(0.70f, 0.90f, 0.060f, HapticEnvelope.SharpDecay, tag: "gun_jam_2", replaceExisting: true, delaySeconds: 0.075f);
            }
        }

        // 13. Injuries & Hard Impacts (Dismember > BreakBone > Dislocate > hard ImpactDamage)
        [HarmonyPatch(typeof(Limb), nameof(Limb.Dismember))]
        [HarmonyPrefix]
        private static void LimbDismemberPrefix(Limb __instance, out bool __state)
        {
            __state = __instance != null && __instance.dismembered;
        }

        [HarmonyPatch(typeof(Limb), nameof(Limb.Dismember))]
        [HarmonyPostfix]
        private static void LimbDismemberPostfix(Limb __instance, bool __state)
        {
            if (PauseHandler.paused || __instance == null || __state) return;
            if (PlayerCamera.main == null || __instance.body != PlayerCamera.main.body) return;
            if (!__instance.dismembered) return;

            HapticsController.PlayHeavyThud(1.00f, 1.00f, 0.520f, tag: "limb_dismember", holdSeconds: 0.240f);
        }

        [HarmonyPatch(typeof(Limb), nameof(Limb.BreakBone))]
        [HarmonyPrefix]
        private static void LimbBreakBonePrefix(Limb __instance, out bool __state)
        {
            __state = __instance != null && __instance.broken;
        }

        [HarmonyPatch(typeof(Limb), nameof(Limb.BreakBone))]
        [HarmonyPostfix]
        private static void LimbBreakBonePostfix(Limb __instance, bool __state)
        {
            if (PauseHandler.paused || __instance == null || __state) return;
            if (PlayerCamera.main == null || __instance.body != PlayerCamera.main.body) return;
            if (!__instance.broken) return;

            HapticsController.PlayHeavyThud(0.92f, 0.96f, 0.340f, tag: "limb_break", holdSeconds: 0.140f);
        }

        [HarmonyPatch(typeof(Limb), nameof(Limb.Dislocate))]
        [HarmonyPrefix]
        private static void LimbDislocatePrefix(Limb __instance, out bool __state)
        {
            __state = __instance != null && __instance.dislocated;
        }

        [HarmonyPatch(typeof(Limb), nameof(Limb.Dislocate))]
        [HarmonyPostfix]
        private static void LimbDislocatePostfix(Limb __instance, bool __state)
        {
            if (PauseHandler.paused || __instance == null || __state) return;
            if (PlayerCamera.main == null || __instance.body != PlayerCamera.main.body) return;
            if (!__instance.dislocated) return;

            HapticsController.PlayHeavyThud(0.72f, 0.82f, 0.220f, tag: "limb_dislocate", holdSeconds: 0.070f);
        }

        [HarmonyPatch(typeof(Limb), nameof(Limb.ImpactDamage))]
        [HarmonyPostfix]
        private static void LimbImpactDamagePostfix(Limb __instance, float force)
        {
            if (PauseHandler.paused || __instance == null || _impactCooldown > 0f) return;
            if (PlayerCamera.main == null || __instance.body != PlayerCamera.main.body) return;

            float threshold = __instance.body.jumpSpeed * 2.0f;
            if (force < threshold) return;

            float t = Mathf.Clamp01((force - threshold) / Mathf.Max(0.01f, __instance.body.jumpSpeed * 3.0f));
            float left = Mathf.Lerp(0.35f, 0.65f, t);
            float right = Mathf.Lerp(0.28f, 0.58f, t);
            float duration = Mathf.Lerp(0.090f, 0.170f, t);
            HapticsController.PlayHeavyThud(left, right, duration, tag: "limb_impact");
            _impactCooldown = 0.22f;
        }

        // 14. LastStandSequence trigger (PlayerCamera.LastStandSequence)
        [HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.LastStandSequence))]
        [HarmonyPrefix]
        private static void LastStandSequencePrefix(PlayerCamera __instance)
        {
            if (PlayerCamera.main != __instance) return;
            _lastStandActive = true;
            _lastStandTimer = 0f;
            _lastStandBeatTimer = 0f;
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
