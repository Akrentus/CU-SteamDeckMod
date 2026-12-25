using System.Collections.Generic;
using System.Text.RegularExpressions;
using CUSteamDeckMod.Aim;
using CUSteamDeckMod.Haptics;
using CUSteamDeckMod.Input;
using CUSteamDeckMod.UI;
using UnityEngine;

namespace CUSteamDeckMod.Loot
{
    /// <summary>
    /// Smart item pickup via LB/RB (5s auto-timeout, dashed pixel tether + corner brackets + HUD nameplate)
    /// and Y compact 6-slot equipment wheel controlled by Right Stick or D-Pad.
    /// </summary>
    public static class SmartPickupController
    {
        private const float HighlightDuration = 5.0f;
        private const float PickupRadius = 10.0f;

        private struct SlotOption
        {
            public string Title;
            public string Subtitle;
            public bool Available;
            public bool IsOccupied;
            public bool CanInteract;
            public int BodySlotIndex; // >= 0 for body slot
            public Item OccupantItem; // item currently in slot or worn in target wear slot
            public bool IsWearAction;
            public Sprite Icon;
            public float AngleRad;
            public float RadiusScale;
        }

        private static GUIStyle _titleStyle;
        private static GUIStyle _subtitleStyle;
        private static GUIStyle _plateTitleStyle;
        private static GUIStyle _badgeKeyStyle;
        private static GUIStyle _arrowBadgeStyle;
        private static GUIStyle _swapTagStyle;
        private static GUIStyle _counterStyle;
        private static GUIStyle _infoStatsStyle;
        private static GUIStyle _infoDescStyle;

        // Cached expanded info for the active item to eliminate per-frame word-wrap jitter
        private static int _cachedInfoItemId = -1;
        private static float _cachedInfoCondition = -1f;
        private static int _cachedInfoRounds = -1;
        private static int _cachedInfoChamber = -1;
        private static bool _cachedInfoRecognizable;
        private static int _cachedInfoInnerW = -1;
        private static string _cachedStatsLine = "";
        private static string _cachedDescText = "";
        private static int _cachedStatsH;
        private static int _cachedDescH;

        private static readonly Regex TmpTagRegex = new Regex("<[^>]+>", RegexOptions.Compiled);

        private static readonly List<Item> _nearbyItems = new List<Item>();
        private static readonly List<LineRenderer> _linePool = new List<LineRenderer>();
        private static readonly List<SlotOption> _slotOptions = new List<SlotOption>();

        private static Transform _lineRoot;
        private static Material _lineMat;
        private static Texture2D _dashedTex;

        private static float _highlightTimer;
        private static int _selectedItemIndex;
        private static Item _selectedItem;

        private static bool _slotMenuOpen;
        private static bool _ignoreYUntilReleasedInWheel;
        private static Item _lootMenuTargetItem;
        private static int _selectedSlotOptionIndex;

        public static bool IsHighlightActive => _highlightTimer > 0f && _nearbyItems.Count > 0;
        public static bool IsSlotMenuOpen => _slotMenuOpen;
        public static bool IsHoldingInfo => IsHighlightActive && GamepadInput.GetButton(GamepadButton.DPadDown);
        public static Item SelectedItem => _selectedItem;
        public static bool ConsumedXThisFrame { get; private set; }
        public static bool ConsumedYThisFrame { get; private set; }

        public static void Reset()
        {
            _highlightTimer = 0f;
            _selectedItem = null;
            _selectedItemIndex = 0;
            _slotMenuOpen = false;
            _ignoreYUntilReleasedInWheel = false;
            _lootMenuTargetItem = null;
            ConsumedXThisFrame = false;
            ConsumedYThisFrame = false;
            _cachedInfoItemId = -1;
            _nearbyItems.Clear();
            HideAllLines();
        }

        public static void Update()
        {
            ConsumedXThisFrame = false;
            ConsumedYThisFrame = false;

            PlayerCamera pc = PlayerCamera.main;
            if (pc == null || pc.body == null || !pc.body.alive || PauseHandler.paused)
            {
                Reset();
                return;
            }

            if (_slotMenuOpen)
            {
                UpdateSlotMenu(pc);
                HideAllLines();
                return;
            }

            if (!CursorAimController.IsWorldGameplayActive())
            {
                _highlightTimer = 0f;
                HideAllLines();
                return;
            }

            bool lbDown = GamepadInput.GetButtonDown(GamepadButton.LB);
            bool rbDown = GamepadInput.GetButtonDown(GamepadButton.RB);

            if (lbDown || rbDown)
            {
                bool wasActive = _highlightTimer > 0f;
                _highlightTimer = HighlightDuration;
                RefreshNearbyItems(pc.body);

                if (_nearbyItems.Count > 0)
                {
                    if (!wasActive || _selectedItem == null)
                    {
                        _selectedItemIndex = 0;
                        float bestDist = float.MaxValue;
                        for (int i = 0; i < _nearbyItems.Count; i++)
                        {
                            float d = Vector2.Distance(_nearbyItems[i].transform.position, pc.body.transform.position);
                            if (d < bestDist)
                            {
                                bestDist = d;
                                _selectedItemIndex = i;
                            }
                        }
                    }
                    else
                    {
                        int dir = rbDown ? 1 : -1;
                        _selectedItemIndex = (_selectedItemIndex + dir + _nearbyItems.Count) % _nearbyItems.Count;
                    }

                    _selectedItem = _nearbyItems[_selectedItemIndex];
                    pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                    HapticsController.PlayMicroTick(0.08f, 0.22f, 0.018f, tag: "loot_cycle");
                }
                else
                {
                    _selectedItem = null;
                }
            }

            if (_highlightTimer > 0f)
            {
                if (GamepadInput.GetButton(GamepadButton.DPadDown))
                {
                    // Keep highlight alive while player holds [↓] Info to read description
                    _highlightTimer = Mathf.Max(_highlightTimer, 0.5f);
                }
                else
                {
                    _highlightTimer -= Time.unscaledDeltaTime;
                }
                RefreshNearbyItems(pc.body);

                if (_nearbyItems.Count == 0)
                {
                    _selectedItem = null;
                    _highlightTimer = 0f;
                    HideAllLines();
                    return;
                }

                int idx = _selectedItem != null ? _nearbyItems.IndexOf(_selectedItem) : -1;
                if (idx >= 0)
                {
                    _selectedItemIndex = idx;
                }
                else
                {
                    _selectedItemIndex = Mathf.Clamp(_selectedItemIndex, 0, _nearbyItems.Count - 1);
                    _selectedItem = _nearbyItems[_selectedItemIndex];
                }

                UpdateLines(pc.body);

                if (GamepadInput.GetButtonDown(GamepadButton.X) && _selectedItem != null)
                {
                    ConsumedXThisFrame = true;
                    UseGroundItem(pc, _selectedItem);
                    return;
                }

                if (GamepadInput.GetButtonDown(GamepadButton.Y) && _selectedItem != null)
                {
                    OpenSlotMenu(pc, _selectedItem);
                    return;
                }
            }
            else
            {
                _selectedItem = null;
                HideAllLines();
            }
        }

        private static void RefreshNearbyItems(Body body)
        {
            _nearbyItems.Clear();
            Vector2 center = body.transform.position;
            Collider2D[] hits = Physics2D.OverlapCircleAll(center, PickupRadius, LayerMask.GetMask("Item"));
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i] == null) continue;
                if (!hits[i].TryGetComponent(out Item item)) continue;
                if (item.transform.parent != null) continue;
                if (body.HoldingItem(item)) continue;
                if (!body.DoPickupCheck(item, noAlerts: true)) continue;
                _nearbyItems.Add(item);
            }

            _nearbyItems.Sort((a, b) =>
            {
                int cmp = a.transform.position.x.CompareTo(b.transform.position.x);
                if (cmp != 0) return cmp;
                return a.transform.position.y.CompareTo(b.transform.position.y);
            });
        }

        private static void EnsureLineRoot()
        {
            if (_lineRoot != null) return;
            GameObject root = new GameObject("CUSteamDeck_LootLines");
            UnityEngine.Object.DontDestroyOnLoad(root);
            _lineRoot = root.transform;

            // Pixel-crisp repeating dash pattern (5 solid + 3 gap)
            _dashedTex = new Texture2D(8, 1, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat
            };
            for (int x = 0; x < 8; x++)
            {
                _dashedTex.SetPixel(x, 0, x < 5 ? Color.white : Color.clear);
            }
            _dashedTex.Apply();

            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Unlit/Transparent");
            _lineMat = new Material(shader)
            {
                mainTexture = _dashedTex
            };
        }

        private static LineRenderer GetLine(int index)
        {
            EnsureLineRoot();
            while (_linePool.Count <= index)
            {
                GameObject go = new GameObject("LootLine_" + _linePool.Count);
                go.transform.SetParent(_lineRoot, false);
                LineRenderer lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.positionCount = 2;
                lr.numCapVertices = 0;
                lr.textureMode = LineTextureMode.Tile;
                lr.material = _lineMat;
                lr.sortingOrder = 500;
                lr.enabled = false;
                _linePool.Add(lr);
            }
            return _linePool[index];
        }

        private static void HideAllLines()
        {
            for (int i = 0; i < _linePool.Count; i++)
            {
                if (_linePool[i] != null)
                {
                    _linePool[i].enabled = false;
                }
            }
        }

        private static void UpdateLines(Body body)
        {
            Vector3 playerPos = body.transform.position;
            playerPos.z = -0.1f;

            if (_lineMat != null)
            {
                _lineMat.mainTextureScale = new Vector2(2.6f, 1f);
            }

            for (int i = 0; i < _nearbyItems.Count; i++)
            {
                Item item = _nearbyItems[i];
                LineRenderer lr = GetLine(i);
                bool selected = (i == _selectedItemIndex);

                Vector3 itemPos = item.transform.position;
                itemPos.z = -0.1f;

                lr.enabled = true;
                lr.SetPosition(0, playerPos);
                lr.SetPosition(1, itemPos);

                float width = selected ? 0.048f : 0.018f;
                lr.startWidth = width;
                lr.endWidth = width;

                if (selected)
                {
                    Color endC = new Color(1f, 0.90f, 0.28f, 0.92f);
                    lr.startColor = new Color(endC.r, endC.g, endC.b, 0.16f);
                    lr.endColor = endC;
                }
                else
                {
                    Color dimC = new Color(0.75f, 0.82f, 0.88f, 0.22f);
                    lr.startColor = new Color(dimC.r, dimC.g, dimC.b, 0.06f);
                    lr.endColor = dimC;
                }
            }

            for (int i = _nearbyItems.Count; i < _linePool.Count; i++)
            {
                if (_linePool[i] != null)
                {
                    _linePool[i].enabled = false;
                }
            }
        }

        private static void OpenSlotMenu(PlayerCamera pc, Item item)
        {
            _slotOptions.Clear();
            Body body = pc.body;

            // Fixed 6 body slots matching game's radial wheel:
            // 12h Mouth (2), 2h Off Hand (1), 4h Lower Back (5), 6h Middle Back (4), 8h Upper Back (3), 10h Main Hand (0)
            (int slotIndex, string label, float angleDeg)[] coreSlots =
            {
                (2, "Mouth", 90f),
                (1, "Off Hand", 30f),
                (5, "Lower Back", -30f),
                (4, "Middle Back", -90f),
                (3, "Upper Back", -150f),
                (0, "Main Hand", 150f)
            };

            HashSet<int> addedSlots = new HashSet<int>();
            foreach (var entry in coreSlots)
            {
                if (entry.slotIndex < 0 || entry.slotIndex >= body.slots.Length) continue;
                addedSlots.Add(entry.slotIndex);
                AddBodySlotOption(body, item, entry.slotIndex, entry.label, entry.angleDeg * Mathf.Deg2Rad, 1.0f);
            }

            for (int i = 0; i < body.slots.Length; i++)
            {
                if (addedSlots.Contains(i)) continue;
                AddBodySlotOption(body, item, i, GetFriendlySlotName(body, i, body.slots[i]), -90f * Mathf.Deg2Rad, 1.45f);
            }

            // External cards for already-worn equipment outside the 6 core slots (e.g. downtorso belt)
            float[] outerAnglesDeg = { 0f, 180f, 60f, -60f, 120f, -120f };
            int externalIdx = 0;
            bool matchedTargetWearSlot = false;

            List<Item> wornWearables = body.GetAllWearables();
            if (wornWearables != null)
            {
                for (int i = 0; i < wornWearables.Count; i++)
                {
                    Item worn = wornWearables[i];
                    if (worn == null || worn.Stats == null) continue;

                    Limb limb = worn.GetComponentInParent<Limb>() ?? body.LimbByName(worn.Stats.desiredWearLimb);
                    bool limbUsable = limb == null || !limb.dismembered;
                    bool sameWearSlot = item.Stats.wearable && item.Stats.wearSlotId == worn.Stats.wearSlotId;
                    if (sameWearSlot) matchedTargetWearSlot = true;

                    float angleDeg = outerAnglesDeg[externalIdx % outerAnglesDeg.Length];
                    float rScale = (externalIdx < 2) ? 1.18f : 1.48f;
                    externalIdx++;

                    _slotOptions.Add(new SlotOption
                    {
                        Title = GetWearableSlotTitle(worn, limb),
                        Subtitle = GetSafeSlotSubtitle(worn),
                        Available = sameWearSlot && limbUsable,
                        IsOccupied = true,
                        CanInteract = CanInteractItems(body, item, worn),
                        BodySlotIndex = -1,
                        OccupantItem = worn,
                        IsWearAction = true,
                        Icon = worn.GetComponent<SpriteRenderer>()?.sprite,
                        AngleRad = angleDeg * Mathf.Deg2Rad,
                        RadiusScale = rScale
                    });
                }
            }

            // If ground item is wearable and no currently worn item occupies its wearSlotId, show Equip card
            if (item.Stats.wearable && !matchedTargetWearSlot)
            {
                Limb desiredLimb = body.LimbByName(item.Stats.desiredWearLimb);
                bool limbUsable = desiredLimb != null && !desiredLimb.dismembered;
                float angleDeg = outerAnglesDeg[externalIdx % outerAnglesDeg.Length];
                float rScale = (externalIdx < 2) ? 1.18f : 1.48f;
                externalIdx++;

                _slotOptions.Add(new SlotOption
                {
                    Title = "Equip / Wear",
                    Subtitle = GetWearableSlotTitle(item, desiredLimb),
                    Available = limbUsable,
                    IsOccupied = false,
                    CanInteract = false,
                    BodySlotIndex = -1,
                    OccupantItem = null,
                    IsWearAction = true,
                    Icon = item.GetComponent<SpriteRenderer>()?.sprite,
                    AngleRad = angleDeg * Mathf.Deg2Rad,
                    RadiusScale = rScale
                });
            }

            if (_slotOptions.Count == 0) return;

            _lootMenuTargetItem = item;
            _slotMenuOpen = true;
            _ignoreYUntilReleasedInWheel = true;
            _selectedSlotOptionIndex = 0;
            for (int i = 0; i < _slotOptions.Count; i++)
            {
                if (_slotOptions[i].Available && !_slotOptions[i].IsOccupied)
                {
                    _selectedSlotOptionIndex = i;
                    break;
                }
            }
            if (!_slotOptions[_selectedSlotOptionIndex].Available)
            {
                for (int i = 0; i < _slotOptions.Count; i++)
                {
                    if (_slotOptions[i].Available)
                    {
                        _selectedSlotOptionIndex = i;
                        break;
                    }
                }
            }

            pc.PlayUISound(PlayerCamera.UISoundType.InventoryOpen);
        }

        private static void AddBodySlotOption(Body body, Item item, int slotIndex, string label, float angleRad, float radiusScale)
        {
            InventorySlot slot = body.slots[slotIndex];
            Item currentInSlot = body.GetItem(slotIndex);
            bool canHold = slot.canPickUp
                && (!item.Stats.onlyHoldInHands || slot.isHand)
                && (!item.Stats.wearable || item.Stats.wearableCanBeHeld);
            bool occupied = currentInSlot != null;

            string sub = occupied
                ? GetSafeSlotSubtitle(currentInSlot)
                : (canHold ? "Empty" : "Unavailable");

            _slotOptions.Add(new SlotOption
            {
                Title = label,
                Subtitle = sub,
                Available = canHold,
                IsOccupied = occupied,
                CanInteract = CanInteractItems(body, item, currentInSlot),
                BodySlotIndex = slotIndex,
                OccupantItem = currentInSlot,
                IsWearAction = false,
                Icon = occupied ? currentInSlot.GetComponent<SpriteRenderer>()?.sprite : null,
                AngleRad = angleRad,
                RadiusScale = radiusScale
            });
        }

        private static string GetSafeSlotSubtitle(Item item)
        {
            string name = GetSafeItemName(item);
            if (item != null && item.TryGetComponent(out Container cont) && cont.maxWeight > 0.01f)
            {
                return $"{name}\n{cont.GetHoldingWeight():0.0}/{cont.maxWeight:0.0}u";
            }
            return name;
        }

        private static string GetWearableSlotTitle(Item wearableItem, Limb limb)
        {
            string raw = limb != null ? limb.name : wearableItem?.Stats?.desiredWearLimb;
            if (!string.IsNullOrEmpty(raw))
            {
                switch (raw.ToLowerInvariant())
                {
                    case "downtorso": return "Down Torso";
                    case "uptorso": return "Upper Torso";
                    case "head": return "Head";
                    case "leftarm": return "Left Arm";
                    case "rightarm": return "Right Arm";
                    case "leftleg": return "Left Leg";
                    case "rightleg": return "Right Leg";
                }
            }
            if (limb != null && !string.IsNullOrEmpty(limb.fullName))
                return limb.fullName;
            return string.IsNullOrEmpty(raw) ? "Worn" : raw;
        }

        private static bool CanInteractItems(Body body, Item groundItem, Item slotItem)
        {
            if (body == null || groundItem == null || slotItem == null) return false;

            if (slotItem.battery != null && (groundItem.Stats.HasTag("tool") || groundItem.Stats.HasTag("battery")))
            {
                return true;
            }

            if (slotItem.TryGetComponent(out Container cont))
            {
                if (groundItem.TryGetComponent(out Container groundCont) && groundCont.GetHoldingWeight() > 0f)
                {
                    return false;
                }
                if (cont.CanHoldItem(groundItem))
                {
                    return true;
                }
            }

            if (body.CanCombine(slotItem, groundItem))
            {
                return true;
            }

            return false;
        }

        private static void UpdateSlotMenu(PlayerCamera pc)
        {
            if (_lootMenuTargetItem == null || _lootMenuTargetItem.transform.parent != null || !pc.body.DoPickupCheck(_lootMenuTargetItem, noAlerts: true))
            {
                CloseSlotMenu(pc, playSound: false);
                return;
            }

            // Right stick selects sector matching the card's direction around the wheel
            Vector2 rs = GamepadInput.RightStick;
            if (rs.magnitude > 0.28f && _slotOptions.Count > 0)
            {
                Vector2 stickDir = rs.normalized;
                int bestIdx = _selectedSlotOptionIndex;
                float bestDot = -2f;

                for (int i = 0; i < _slotOptions.Count; i++)
                {
                    float ang = _slotOptions[i].AngleRad;
                    Vector2 optDir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                    float dot = Vector2.Dot(stickDir, optDir);
                    if (dot > bestDot)
                    {
                        bestDot = dot;
                        bestIdx = i;
                    }
                }
                if (bestIdx != _selectedSlotOptionIndex)
                {
                    _selectedSlotOptionIndex = bestIdx;
                    pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                    HapticsController.PlayMicroTick(0.08f, 0.22f, 0.018f, tag: "wheel_slot");
                }
            }

            // 2D spatial D-Pad navigation based on card screen positions
            Vector2 dpadDir = Vector2.zero;
            if (GamepadInput.GetDPadStep(GamepadButton.DPadUp)) dpadDir = Vector2.up;
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadDown)) dpadDir = Vector2.down;
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadLeft)) dpadDir = Vector2.left;
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadRight)) dpadDir = Vector2.right;

            if (dpadDir != Vector2.zero && _slotOptions.Count > 1 && _selectedSlotOptionIndex >= 0 && _selectedSlotOptionIndex < _slotOptions.Count)
            {
                GetWheelRadii(out float rx, out float ry);
                Vector2 curPos = GetOptionScreenOffset(_slotOptions[_selectedSlotOptionIndex], rx, ry);
                int bestIdx = -1;
                float bestScore = float.MaxValue;

                for (int i = 0; i < _slotOptions.Count; i++)
                {
                    if (i == _selectedSlotOptionIndex) continue;
                    Vector2 candPos = GetOptionScreenOffset(_slotOptions[i], rx, ry);
                    Vector2 delta = candPos - curPos;
                    float dist = delta.magnitude;
                    if (dist < 1f) continue;

                    float dot = Vector2.Dot(dpadDir, delta / dist);
                    if (dot <= 0.15f) continue;

                    float score = dist * (1f + (1f - dot) * 2.5f);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestIdx = i;
                    }
                }

                if (bestIdx >= 0 && bestIdx != _selectedSlotOptionIndex)
                {
                    _selectedSlotOptionIndex = bestIdx;
                    pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                    HapticsController.PlayMicroTick(0.08f, 0.22f, 0.018f, tag: "wheel_slot");
                }
            }

            if (GamepadInput.GetButtonDown(GamepadButton.X))
            {
                ConsumedXThisFrame = true;
                Item target = _lootMenuTargetItem;
                UseGroundItem(pc, target);
                _slotMenuOpen = false;
                _lootMenuTargetItem = null;
                _highlightTimer = 0f;
                _selectedItem = null;
                HideAllLines();
                return;
            }

            if (GamepadInput.GetButtonDown(GamepadButton.B))
            {
                CloseSlotMenu(pc, playSound: true);
                return;
            }

            // Prevent the Y press that opened the wheel from triggering [Y] Interact until released
            if (_ignoreYUntilReleasedInWheel)
            {
                if (!GamepadInput.GetButton(GamepadButton.Y))
                {
                    _ignoreYUntilReleasedInWheel = false;
                }
            }
            else if (GamepadInput.GetButtonDown(GamepadButton.Y))
            {
                if (_selectedSlotOptionIndex >= 0 && _selectedSlotOptionIndex < _slotOptions.Count)
                {
                    SlotOption opt = _slotOptions[_selectedSlotOptionIndex];
                    if (opt.CanInteract && opt.OccupantItem != null)
                    {
                        ConsumedYThisFrame = true;
                        TryInteractGroundWithSlotItem(pc, _lootMenuTargetItem, opt.OccupantItem);
                        _slotMenuOpen = false;
                        _lootMenuTargetItem = null;
                        _highlightTimer = 0f;
                        _selectedItem = null;
                        HideAllLines();
                        return;
                    }
                }
            }

            if (GamepadInput.GetButtonDown(GamepadButton.A) || GamepadInput.GetButtonDown(GamepadButton.LT))
            {
                ConfirmSlotSelection(pc);
            }
        }

        private static void ConfirmSlotSelection(PlayerCamera pc)
        {
            if (_selectedSlotOptionIndex < 0 || _selectedSlotOptionIndex >= _slotOptions.Count)
            {
                CloseSlotMenu(pc, playSound: false);
                return;
            }

            SlotOption opt = _slotOptions[_selectedSlotOptionIndex];
            if (!opt.Available)
            {
                pc.PlayUISound(PlayerCamera.UISoundType.Deny);
                return;
            }

            Body body = pc.body;
            Item item = _lootMenuTargetItem;

            if (!body.DoPickupCheck(item))
            {
                CloseSlotMenu(pc, playSound: false);
                return;
            }

            if (opt.IsWearAction)
            {
                if (opt.OccupantItem != null)
                {
                    body.DropWearable(opt.OccupantItem);
                }
                body.WearWearable(item);
                pc.UpdateWearables();
                pc.PlayUISound(PlayerCamera.UISoundType.Click);
            }
            else if (opt.BodySlotIndex >= 0 && opt.BodySlotIndex < body.slots.Length)
            {
                if (body.HoldingItem(opt.BodySlotIndex))
                {
                    body.DropItem(opt.BodySlotIndex);
                }
                body.PickUpItem(item, opt.BodySlotIndex);
                pc.PlayUISound(PlayerCamera.UISoundType.Click);
            }

            _slotMenuOpen = false;
            _lootMenuTargetItem = null;
            _highlightTimer = 0f;
            _selectedItem = null;
            HideAllLines();
        }

        /// <summary>
        /// Mirrors PlayerCamera.TryPerformInventoryAction for interacting a ground item onto a slot/worn item
        /// (load/unload battery, pack into container, combine stacks/ammo/magazines/liquids).
        /// </summary>
        private static void TryInteractGroundWithSlotItem(PlayerCamera pc, Item groundItem, Item slotItem)
        {
            if (pc == null || pc.body == null || groundItem == null || slotItem == null) return;
            Body body = pc.body;

            if (!body.conscious) return;
            if (!body.allowUseItem)
            {
                pc.UseFailUnhappiness();
                return;
            }
            if (!body.DoPickupCheck(groundItem)) return;

            bool interacted = false;

            if (slotItem.battery != null)
            {
                if (groundItem.Stats.HasTag("tool"))
                {
                    slotItem.battery.UnloadBattery();
                    interacted = true;
                }
                else if (groundItem.Stats.HasTag("battery"))
                {
                    slotItem.battery.LoadBattery(groundItem);
                    interacted = true;
                }
            }

            if (!interacted && slotItem.TryGetComponent(out Container cont))
            {
                if (groundItem.TryGetComponent(out Container groundCont) && groundCont.GetHoldingWeight() > 0f)
                {
                    pc.DoAlert(Locale.GetOther("alertcontainerstacking"));
                    return;
                }
                if (cont.CanHoldItem(groundItem))
                {
                    cont.UnloadItem(groundItem);
                    cont.LoadItem(groundItem);
                    pc.PlayBackpackSound();
                    pc.RepopulateContainer();
                    interacted = true;
                }
                else
                {
                    pc.PlayUISound(PlayerCamera.UISoundType.Deny);
                    return;
                }
            }

            if (!interacted && body.CanCombine(slotItem, groundItem))
            {
                body.CombineItems(slotItem, groundItem);
                pc.RepopulateContainer();
                interacted = true;
            }

            if (interacted)
            {
                pc.UpdateWearables();
                pc.PlayUISound(PlayerCamera.UISoundType.Click);
                HapticsController.PlayCrispTap(0.45f, 0.70f, 0.065f, tag: "loot_interact");
            }
            else
            {
                pc.PlayUISound(PlayerCamera.UISoundType.Deny);
            }
        }

        private static void UseGroundItem(PlayerCamera pc, Item item)
        {
            if (pc == null || pc.body == null || item == null) return;
            Body body = pc.body;

            if (!body.conscious || pc.blockItemUsage) return;
            if (!body.allowUseItem)
            {
                pc.UseFailUnhappiness();
                return;
            }
            if (!body.DoPickupCheck(item)) return;

            bool used = false;
            if (item.Stats.usable)
            {
                body.UseItem(item);
                used = true;
            }
            else if (item.Stats.wearable)
            {
                body.WearWearable(item);
                pc.UpdateWearables();
                used = true;
            }

            if (used)
            {
                pc.RepopulateContainer();
                pc.PlayUISound(PlayerCamera.UISoundType.Click);
            }
            else
            {
                pc.PlayUISound(PlayerCamera.UISoundType.Deny);
            }
        }

        private static void GetWheelRadii(out float radiusX, out float radiusY)
        {
            radiusX = Mathf.Clamp(Screen.width * 0.245f, 275f, 385f);
            radiusY = Mathf.Clamp(Screen.height * 0.275f, 190f, 265f);
        }

        private static Vector2 GetOptionScreenOffset(SlotOption opt, float radiusX, float radiusY)
        {
            return new Vector2(Mathf.Cos(opt.AngleRad) * radiusX, Mathf.Sin(opt.AngleRad) * radiusY) * opt.RadiusScale;
        }

        private static void CloseSlotMenu(PlayerCamera pc, bool playSound)
        {
            _slotMenuOpen = false;
            _lootMenuTargetItem = null;
            if (playSound && pc != null)
            {
                pc.PlayUISound(PlayerCamera.UISoundType.InventoryClose);
            }
        }

        private static string GetFriendlySlotName(Body body, int idx, InventorySlot slot)
        {
            if (slot.isHand)
            {
                return body.handSlot == idx ? "Active Hand" : "Off Hand";
            }
            if (slot.limb != null && !string.IsNullOrEmpty(slot.limb.shortName))
            {
                return $"{slot.limb.shortName} Slot";
            }
            return $"Pocket {idx + 1}";
        }

        private static string GetSafeItemName(Item item)
        {
            return UIOverlayHelper.GetMaskedItemName(item);
        }

        public static void OnGUI()
        {
            if (PlayerCamera.main == null || Camera.main == null) return;

            if (_slotMenuOpen && _lootMenuTargetItem != null)
            {
                DrawSlotMenuGUI();
                return;
            }

            if (IsHighlightActive && _selectedItem != null)
            {
                DrawHighlightTargetGUI();
            }
        }

        private static void DrawHighlightTargetGUI()
        {
            EnsureMenuStyles();
            float uiScale = Mathf.Clamp(Screen.height / 800f, 0.85f, 1.5f);

            // 1. Subtle dim micro-dots on secondary pickable items in range
            for (int i = 0; i < _nearbyItems.Count; i++)
            {
                Item item = _nearbyItems[i];
                if (item == null || item == _selectedItem) continue;
                Vector3 isp = Camera.main.WorldToScreenPoint(item.transform.position);
                if (isp.z <= 0f) continue;

                float dotSize = Mathf.Round(4f * uiScale);
                float dx = Mathf.Round(isp.x - dotSize * 0.5f);
                float dy = Mathf.Round((Screen.height - isp.y) - dotSize * 0.5f);
                UIOverlayHelper.DrawSolidRect(new Rect(dx - 1f, dy - 1f, dotSize + 2f, dotSize + 2f), new Color(0f, 0f, 0f, 0.55f));
                UIOverlayHelper.DrawSolidRect(new Rect(dx, dy, dotSize, dotSize), new Color(0.72f, 0.78f, 0.85f, 0.50f));
            }

            // 2. Selected item: 4 pulsing pixel corner brackets + square tether endpoint node + HUD nameplate
            Vector3 sp = Camera.main.WorldToScreenPoint(_selectedItem.transform.position);
            if (sp.z <= 0f) return;

            float gx = Mathf.Round(sp.x);
            float gy = Mathf.Round(Screen.height - sp.y);

            float pulse = Mathf.Round(1.5f * Mathf.Sin(Time.unscaledTime * 5.0f));
            float halfBox = Mathf.Round(20f * uiScale) + pulse;
            float bracketArm = Mathf.Round(7f * uiScale);
            Color gold = new Color(1f, 0.90f, 0.28f, 0.98f);

            Rect bracketRect = new Rect(gx - halfBox, gy - halfBox, halfBox * 2f, halfBox * 2f);
            UIOverlayHelper.DrawCornerBrackets(bracketRect, bracketArm, 2f, gold);

            // Small square node at tether endpoint
            float nodeSz = Mathf.Round(5f * uiScale);
            Rect nodeRect = new Rect(gx - nodeSz * 0.5f, gy - nodeSz * 0.5f, nodeSz, nodeSz);
            UIOverlayHelper.DrawSolidRect(new Rect(nodeRect.x - 1f, nodeRect.y - 1f, nodeRect.width + 2f, nodeRect.height + 2f), new Color(0f, 0f, 0f, 0.85f));
            UIOverlayHelper.DrawSolidRect(nodeRect, gold);

            // HUD-style nameplate above target (expands downward while D-Pad Down is held)
            string itemName = GetSafeItemName(_selectedItem);
            bool hasCount = _nearbyItems.Count > 1;
            bool canQuickUse = _selectedItem.Stats.usable || _selectedItem.Stats.wearable;
            bool showExpanded = IsHoldingInfo;

            int pad = Mathf.RoundToInt(8f * uiScale);
            int badgeSize = Mathf.RoundToInt(25f * uiScale);
            int headerH = Mathf.RoundToInt(34f * uiScale);

            GUIContent nameContent = new GUIContent(itemName);
            int nameW = Mathf.CeilToInt(_plateTitleStyle.CalcSize(nameContent).x);

            string countStr = hasCount ? $"{_selectedItemIndex + 1}/{_nearbyItems.Count}" : "";
            GUIContent countContent = new GUIContent(countStr);
            int countW = hasCount ? Mathf.CeilToInt(_counterStyle.CalcSize(countContent).x) + 6 : 0;

            GUIContent useTextContent = new GUIContent(canQuickUse ? "Use" : "");
            int useSectionW = canQuickUse
                ? (badgeSize + 4 + Mathf.CeilToInt(_counterStyle.CalcSize(useTextContent).x) + 6)
                : 0;

            GUIContent infoTextContent = new GUIContent("Info");
            int infoSectionW = badgeSize + 5 + Mathf.CeilToInt(_counterStyle.CalcSize(infoTextContent).x) + 4;

            int compactW = pad + badgeSize + 6 + nameW
                + (hasCount ? 6 + countW : 0)
                + (canQuickUse ? 6 + useSectionW : 0)
                + 6 + infoSectionW
                + pad;

            int plateW = compactW;
            int plateH = headerH;
            string statsLine = "";
            string descText = "";
            int statsH = 0;
            int descH = 0;

            if (showExpanded)
            {
                int fixedExpandedW = Mathf.RoundToInt(Mathf.Clamp(Screen.width * 0.30f, 340f, 430f));
                plateW = Mathf.Max(compactW, fixedExpandedW);
                int innerW = plateW - pad * 2;

                GetCachedExpandedInfo(_selectedItem, innerW, out statsLine, out descText, out statsH, out descH);

                int bodyH = pad
                    + (statsH > 0 ? statsH + 6 : 0)
                    + (descH > 0 ? descH : 0)
                    + pad;
                plateH = headerH + 1 + bodyH;
            }

            int plateX = Mathf.Clamp(Mathf.RoundToInt(gx - plateW * 0.5f), 8, Mathf.Max(8, Screen.width - plateW - 8));
            float aboveY = gy - halfBox - plateH - 10f * uiScale;
            int plateY = aboveY >= 8f
                ? Mathf.RoundToInt(aboveY)
                : Mathf.Clamp(Mathf.RoundToInt(gy + halfBox + 10f * uiScale), 8, Mathf.Max(8, Screen.height - plateH - 8));

            Rect plateRect = new Rect(plateX, plateY, plateW, plateH);
            UIOverlayHelper.DrawSolidRect(plateRect, new Color(0.05f, 0.06f, 0.08f, 0.92f));
            UIOverlayHelper.DrawPixelOutline(plateRect, gold, 1f, shadow: true);

            int cursorX = plateX + pad;
            int badgeY = plateY + Mathf.RoundToInt((headerH - badgeSize) * 0.5f);

            // Inverted [Y] badge
            Rect yBadge = new Rect(cursorX, badgeY, badgeSize, badgeSize);
            UIOverlayHelper.DrawSolidRect(yBadge, new Color(0.96f, 0.96f, 0.96f, 0.98f));
            _badgeKeyStyle.normal.textColor = new Color(0.05f, 0.06f, 0.08f, 1f);
            GUI.Label(yBadge, "Y", _badgeKeyStyle);
            cursorX += badgeSize + 6;

            // Masked item name
            _plateTitleStyle.normal.textColor = Color.white;
            GUI.Label(new Rect(cursorX, plateY, nameW, headerH), nameContent, _plateTitleStyle);
            cursorX += nameW;

            // Compact counter 1/N
            if (hasCount)
            {
                cursorX += 6;
                _counterStyle.normal.textColor = gold;
                GUI.Label(new Rect(cursorX, plateY, countW, headerH), countContent, _counterStyle);
                cursorX += countW;
            }

            // Optional [X] Use tag
            if (canQuickUse)
            {
                cursorX += 6;
                Rect xBadge = new Rect(cursorX, badgeY, badgeSize, badgeSize);
                UIOverlayHelper.DrawSolidRect(xBadge, new Color(0.75f, 0.88f, 1f, 0.95f));
                _badgeKeyStyle.normal.textColor = new Color(0.05f, 0.06f, 0.08f, 1f);
                GUI.Label(xBadge, "X", _badgeKeyStyle);
                cursorX += badgeSize + 4;

                _counterStyle.normal.textColor = new Color(0.75f, 0.88f, 1f, 1f);
                GUI.Label(new Rect(cursorX, plateY, useSectionW - badgeSize - 4, headerH), useTextContent, _counterStyle);
                cursorX += useSectionW - badgeSize - 4;
            }

            // Compact [↓] Info badge with larger arrow glyph
            cursorX += 6;
            Color infoCol = showExpanded ? gold : new Color(0.76f, 0.86f, 0.92f, 0.95f);
            Rect downBadge = new Rect(cursorX, badgeY, badgeSize, badgeSize);
            UIOverlayHelper.DrawSolidRect(downBadge, infoCol);
            _arrowBadgeStyle.normal.textColor = new Color(0.05f, 0.06f, 0.08f, 1f);
            GUI.Label(downBadge, "↓", _arrowBadgeStyle);
            cursorX += badgeSize + 5;

            _counterStyle.normal.textColor = infoCol;
            GUI.Label(new Rect(cursorX, plateY, infoSectionW - badgeSize - 5, headerH), infoTextContent, _counterStyle);

            // Expanded bottom section inside the same container
            if (showExpanded)
            {
                int dividerY = plateY + headerH;
                UIOverlayHelper.DrawSolidRect(new Rect(plateX + 2, dividerY, plateW - 4, 1), new Color(1f, 1f, 1f, 0.22f));

                int innerW = plateW - pad * 2;
                int textY = dividerY + 1 + pad;

                if (statsH > 0)
                {
                    _infoStatsStyle.normal.textColor = gold;
                    GUI.Label(new Rect(plateX + pad, textY, innerW, statsH), statsLine, _infoStatsStyle);
                    textY += statsH + 6;
                }

                if (descH > 0)
                {
                    _infoDescStyle.normal.textColor = new Color(0.88f, 0.90f, 0.94f, 1f);
                    GUI.Label(new Rect(plateX + pad, textY, innerW, descH), descText, _infoDescStyle);
                }
            }
        }

        private static void GetCachedExpandedInfo(
            Item item,
            int innerW,
            out string statsLine,
            out string descText,
            out int statsH,
            out int descH)
        {
            int itemId = item.GetInstanceID();
            bool recognizable = item.Stats != null && item.Stats.rec != null && item.Stats.rec.recognizable;
            float cond = item.condition;
            int rounds = -1;
            int chamber = -1;
            if (item.TryGetComponent(out GunScript gun))
            {
                rounds = gun.roundsInMag;
                chamber = (int)gun.roundInChamber;
            }

            bool dirty = _cachedInfoItemId != itemId
                || _cachedInfoInnerW != innerW
                || _cachedInfoRecognizable != recognizable
                || Mathf.Abs(_cachedInfoCondition - cond) > 0.005f
                || _cachedInfoRounds != rounds
                || _cachedInfoChamber != chamber;

            if (dirty)
            {
                _cachedInfoItemId = itemId;
                _cachedInfoInnerW = innerW;
                _cachedInfoRecognizable = recognizable;
                _cachedInfoCondition = cond;
                _cachedInfoRounds = rounds;
                _cachedInfoChamber = chamber;

                BuildExpandedInfo(item, out _cachedStatsLine, out _cachedDescText);
                _cachedStatsH = !string.IsNullOrEmpty(_cachedStatsLine)
                    ? Mathf.CeilToInt(_infoStatsStyle.CalcHeight(new GUIContent(_cachedStatsLine), innerW))
                    : 0;
                _cachedDescH = !string.IsNullOrEmpty(_cachedDescText)
                    ? Mathf.CeilToInt(_infoDescStyle.CalcHeight(new GUIContent(_cachedDescText), innerW))
                    : 0;
            }

            statsLine = _cachedStatsLine;
            descText = _cachedDescText;
            statsH = _cachedStatsH;
            descH = _cachedDescH;
        }

        private static void BuildExpandedInfo(Item item, out string statsLine, out string descText)
        {
            statsLine = "";
            descText = "";
            if (item == null) return;

            bool recognizable = item.Stats != null && item.Stats.rec != null && item.Stats.rec.recognizable;
            if (recognizable)
            {
                List<string> parts = new List<string>
                {
                    $"Weight: {item.totalWeight:0.##}u"
                };

                if (item.TryGetComponent(out Container cont))
                {
                    parts.Add($"Load: {cont.GetHoldingWeight():0.##}/{cont.maxWeight:0.##}u");
                }
                else
                {
                    parts.Add($"Cond: {Mathf.RoundToInt(Mathf.Clamp01(item.condition) * 100f)}%");
                }

                if (item.TryGetComponent(out GunScript gun))
                {
                    int chamber = gun.roundInChamber == GunScript.RoundInChamber.Round ? 1 : 0;
                    parts.Add($"{gun.ammoType} ({gun.roundsInMag}+{chamber}/{gun.magCapacity})");
                }

                statsLine = string.Join("  •  ", parts);
            }
            else if (item.Stats != null && item.Stats.rec != null)
            {
                statsLine = $"???  •  INT {item.Stats.rec.min}+";
            }

            bool prevAlwaysExpand = PlayerCamera.alwaysExpandDescriptions;
            try
            {
                PlayerCamera.alwaysExpandDescriptions = true;
                string rawDesc = PlayerCamera.ItemHoverDescription(item).Item2 ?? "";
                string clean = TmpTagRegex.Replace(rawDesc, "");
                // Collapse excessive blank lines after tag stripping
                clean = Regex.Replace(clean, @"\n{3,}", "\n\n").Trim();
                descText = clean;
            }
            finally
            {
                PlayerCamera.alwaysExpandDescriptions = prevAlwaysExpand;
            }
        }

        private static void EnsureMenuStyles()
        {
            if (_titleStyle == null)
            {
                _titleStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleLeft,
                    fontSize = 14,
                    fontStyle = FontStyle.Bold,
                    wordWrap = true,
                    padding = new RectOffset(0, 0, 0, 0)
                };
            }
            if (_subtitleStyle == null)
            {
                _subtitleStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleLeft,
                    fontSize = 12,
                    fontStyle = FontStyle.Normal,
                    wordWrap = true,
                    padding = new RectOffset(0, 0, 0, 0)
                };
            }
            if (_plateTitleStyle == null)
            {
                _plateTitleStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleLeft,
                    fontSize = 15,
                    fontStyle = FontStyle.Bold,
                    wordWrap = false,
                    padding = new RectOffset(0, 0, 0, 0)
                };
            }
            if (_badgeKeyStyle == null)
            {
                _badgeKeyStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 14,
                    fontStyle = FontStyle.Bold,
                    wordWrap = false,
                    padding = new RectOffset(0, 0, 0, 0)
                };
            }
            if (_arrowBadgeStyle == null)
            {
                _arrowBadgeStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 17,
                    fontStyle = FontStyle.Bold,
                    wordWrap = false,
                    padding = new RectOffset(0, 0, 0, 0)
                };
            }
            if (_swapTagStyle == null)
            {
                _swapTagStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 10,
                    fontStyle = FontStyle.Bold,
                    wordWrap = false,
                    padding = new RectOffset(0, 0, 0, 0)
                };
            }
            if (_counterStyle == null)
            {
                _counterStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 14,
                    fontStyle = FontStyle.Bold,
                    wordWrap = false,
                    padding = new RectOffset(0, 0, 0, 0)
                };
            }
            if (_infoStatsStyle == null)
            {
                _infoStatsStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.UpperLeft,
                    fontSize = 15,
                    fontStyle = FontStyle.Bold,
                    wordWrap = true,
                    padding = new RectOffset(0, 0, 0, 0)
                };
            }
            if (_infoDescStyle == null)
            {
                _infoDescStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.UpperLeft,
                    fontSize = 14,
                    fontStyle = FontStyle.Normal,
                    wordWrap = true,
                    padding = new RectOffset(0, 0, 0, 0)
                };
            }
        }

        private static void DrawSlotMenuGUI()
        {
            EnsureMenuStyles();

            // 1. Subtle screen backdrop dim (~38% black)
            UIOverlayHelper.DrawSolidRect(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.38f));

            Vector2 center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            GetWheelRadii(out float radiusX, out float radiusY);

            bool hasSelected = _selectedSlotOptionIndex >= 0 && _selectedSlotOptionIndex < _slotOptions.Count;
            SlotOption activeOpt = hasSelected ? _slotOptions[_selectedSlotOptionIndex] : default;

            // 2. Compute all slot card positions first so we can draw the direction pointer behind cards
            float baseCardW = Mathf.Clamp(Screen.width * 0.16f, 195f, 228f);
            float iconSize = 34f;
            const float padX = 8f;
            const float padY = 8f;
            float textColW = baseCardW - padX * 2f - iconSize - 8f;

            Rect[] cardRects = new Rect[_slotOptions.Count];
            Vector2[] cardCenters = new Vector2[_slotOptions.Count];

            for (int i = 0; i < _slotOptions.Count; i++)
            {
                SlotOption opt = _slotOptions[i];
                Vector2 offset = new Vector2(Mathf.Cos(opt.AngleRad) * radiusX, -Mathf.Sin(opt.AngleRad) * radiusY) * opt.RadiusScale;
                Vector2 pos = center + offset;

                bool selected = (i == _selectedSlotOptionIndex);
                float scale = selected ? 1.05f : 1.0f;
                bool hasDualHeader = selected && opt.Available && opt.IsOccupied && opt.CanInteract;
                float extraHeaderH = hasDualHeader ? 20f : 0f;

                float titleH = _titleStyle.CalcHeight(new GUIContent(opt.Title), textColW);
                float subH = _subtitleStyle.CalcHeight(new GUIContent(opt.Subtitle), textColW);
                float minBodyH = Mathf.Max(iconSize, titleH + 2f + subH);
                float baseCardH = Mathf.Max(66f, padY * 2f + minBodyH);

                float w = Mathf.Round(baseCardW * scale);
                float h = Mathf.Round(baseCardH * scale + extraHeaderH);
                cardRects[i] = new Rect(Mathf.Round(pos.x - w * 0.5f), Mathf.Round(pos.y - h * 0.5f), w, h);
                cardCenters[i] = pos;
            }

            // 3. Center item card dimensions (computed before pointer so connector nodes align to card edges)
            float centerW = Mathf.Clamp(Screen.width * 0.215f, 260f, 305f);
            const float cPad = 10f;
            float cIconSz = 38f;
            float cTextW = centerW - cPad * 2f - cIconSz - 10f;

            GUIContent centerTitle = new GUIContent(GetSafeItemName(_lootMenuTargetItem));
            string putOrSwap = !hasSelected
                ? "[A] Put"
                : (!activeOpt.Available
                    ? ""
                    : (activeOpt.IsOccupied
                        ? "[A] Swap"
                        : (activeOpt.IsWearAction ? "[A] Equip" : "[A] Put")));
            string yInteract = (hasSelected && activeOpt.CanInteract) ? "[Y] Interact" : "";
            string actionHints = "";
            if (!string.IsNullOrEmpty(putOrSwap) && !string.IsNullOrEmpty(yInteract))
                actionHints = $"{putOrSwap}   {yInteract}";
            else if (!string.IsNullOrEmpty(putOrSwap))
                actionHints = putOrSwap;
            else if (!string.IsNullOrEmpty(yInteract))
                actionHints = yInteract;

            string hintLine = string.IsNullOrEmpty(actionHints)
                ? "[R-Stick/D-Pad] Select   [X] Use   [B] Cancel"
                : $"[R-Stick/D-Pad] Select   {actionHints}   [X] Use   [B] Cancel";
            GUIContent centerHint = new GUIContent(hintLine);

            float cTitleH = _titleStyle.CalcHeight(centerTitle, cTextW);
            float cTopBlockH = Mathf.Max(cIconSz, cTitleH + 10f);
            float cHintH = _subtitleStyle.CalcHeight(centerHint, centerW - cPad * 2f);
            float centerH = Mathf.Max(88f, cPad * 2f + cTopBlockH + 8f + cHintH);
            Rect centerRect = new Rect(Mathf.Round(center.x - centerW * 0.5f), Mathf.Round(center.y - centerH * 0.5f), centerW, centerH);

            // 4. Draw direction pointer from center card border to selected card border
            if (hasSelected)
            {
                bool activeDual = activeOpt.Available && activeOpt.IsOccupied && activeOpt.CanInteract;
                Color pointerCol;
                if (!activeOpt.Available && !activeOpt.CanInteract)
                    pointerCol = new Color(0.85f, 0.30f, 0.30f, 0.75f);
                else if (activeDual)
                    pointerCol = new Color(0.86f, 0.92f, 0.96f, 0.92f);
                else if (!activeOpt.Available && activeOpt.CanInteract)
                    pointerCol = new Color(0.220f, 0.741f, 0.973f, 0.92f);
                else if (activeOpt.IsOccupied)
                    pointerCol = new Color(0.898f, 0.627f, 0.141f, 0.92f);
                else
                    pointerCol = new Color(0.35f, 0.95f, 0.60f, 0.90f);

                Rect targetBox = cardRects[_selectedSlotOptionIndex];
                Vector2 dir = (targetBox.center - centerRect.center).normalized;
                if (dir.sqrMagnitude > 0.0001f)
                {
                    Vector2 startPt = GetRectEdgePoint(centerRect, dir);
                    Vector2 endPt = GetRectEdgePoint(targetBox, -dir);
                    if (Vector2.Dot(endPt - startPt, dir) > 4f)
                    {
                        UIOverlayHelper.DrawLineScreen(startPt, endPt, 2f, pointerCol);
                        UIOverlayHelper.DrawSolidRect(new Rect(Mathf.Round(startPt.x - 2f), Mathf.Round(startPt.y - 2f), 4f, 4f), pointerCol);
                        UIOverlayHelper.DrawSolidRect(new Rect(Mathf.Round(endPt.x - 2f), Mathf.Round(endPt.y - 2f), 4f, 4f), pointerCol);
                    }
                }
            }

            // 5. Draw Center item card (icon + masked name + durability bar + stylized button hints)
            UIOverlayHelper.DrawSolidRect(centerRect, new Color(0.05f, 0.06f, 0.08f, 0.94f));
            UIOverlayHelper.DrawPixelOutline(centerRect, new Color(0.90f, 0.92f, 0.96f, 0.95f), 1f, shadow: true);

            // Target item icon box
            Rect cIconBox = new Rect(centerRect.x + cPad, centerRect.y + cPad, cIconSz, cIconSz);
            UIOverlayHelper.DrawSolidRect(cIconBox, new Color(0.10f, 0.11f, 0.14f, 0.95f));
            UIOverlayHelper.DrawPixelOutline(cIconBox, new Color(1f, 1f, 1f, 0.22f), 1f, shadow: false);
            Sprite targetSprite = _lootMenuTargetItem.GetComponent<SpriteRenderer>()?.sprite;
            UIOverlayHelper.DrawSpriteIcon(new Rect(cIconBox.x + 3f, cIconBox.y + 3f, cIconSz - 6f, cIconSz - 6f), targetSprite, Color.white);

            // Target item masked name + condition bar
            float cRightX = cIconBox.xMax + 10f;
            _titleStyle.normal.textColor = Color.white;
            GUI.Label(new Rect(cRightX, centerRect.y + cPad, cTextW, cTitleH), centerTitle, _titleStyle);

            float cond = _lootMenuTargetItem.container != null
                ? Mathf.Clamp01(_lootMenuTargetItem.container.GetHoldingWeight() / Mathf.Max(0.01f, _lootMenuTargetItem.container.maxWeight))
                : Mathf.Clamp01(_lootMenuTargetItem.condition);
            Rect barBg = new Rect(cRightX, centerRect.y + cPad + cTitleH + 4f, cTextW, 4f);
            UIOverlayHelper.DrawSolidRect(barBg, new Color(0.16f, 0.17f, 0.20f, 1f));
            if (cond > 0f)
            {
                Color condColor = PlayerCamera.ConditionToColor(_lootMenuTargetItem.condition);
                UIOverlayHelper.DrawSolidRect(new Rect(barBg.x, barBg.y, barBg.width * cond, barBg.height), condColor);
            }

            // Bottom hint bar inside center card
            _subtitleStyle.normal.textColor = new Color(0.76f, 0.80f, 0.86f);
            TextAnchor prevHintAlign = _subtitleStyle.alignment;
            _subtitleStyle.alignment = TextAnchor.MiddleCenter;
            GUI.Label(new Rect(centerRect.x + cPad, centerRect.y + cPad + cTopBlockH + 8f, centerW - cPad * 2f, cHintH), centerHint, _subtitleStyle);
            _subtitleStyle.alignment = prevHintAlign;

            // 6. Render each slot card
            for (int i = 0; i < _slotOptions.Count; i++)
            {
                SlotOption opt = _slotOptions[i];
                Rect box = cardRects[i];
                bool selected = (i == _selectedSlotOptionIndex);
                bool canSwap = selected && opt.Available && opt.IsOccupied;
                bool canInteract = selected && opt.CanInteract;
                bool hasDualHeader = canSwap && canInteract;

                Color bg;
                Color border;

                if (!opt.Available && !opt.CanInteract)
                {
                    bg = new Color(0.14f, 0.06f, 0.06f, 0.90f);
                    border = selected ? new Color(0.95f, 0.35f, 0.35f, 1f) : new Color(0.55f, 0.20f, 0.20f, 0.75f);
                }
                else if (hasDualHeader)
                {
                    bg = new Color(14f / 255f, 18f / 255f, 24f / 255f, 0.94f);
                    border = new Color(0.86f, 0.91f, 0.95f, 1.0f);
                }
                else if (!opt.Available && opt.CanInteract)
                {
                    if (selected)
                    {
                        bg = new Color(0.06f, 0.13f, 0.16f, 0.95f);
                        border = new Color(0.220f, 0.741f, 0.973f, 1.0f);
                    }
                    else
                    {
                        bg = new Color(0.05f, 0.06f, 0.08f, 0.92f);
                        border = new Color(0.28f, 0.58f, 0.68f, 0.75f);
                    }
                }
                else if (selected)
                {
                    if (opt.IsOccupied)
                    {
                        bg = new Color(0.16f, 0.11f, 0.05f, 0.95f);
                        border = new Color(0.898f, 0.627f, 0.141f, 1.0f);
                    }
                    else
                    {
                        bg = new Color(0.06f, 0.14f, 0.11f, 0.95f);
                        border = new Color(0.35f, 0.95f, 0.60f, 1.0f);
                    }
                }
                else
                {
                    bg = new Color(0.05f, 0.06f, 0.08f, 0.92f);
                    border = opt.IsOccupied
                        ? new Color(0.65f, 0.48f, 0.22f, 0.70f)
                        : new Color(0.45f, 0.50f, 0.56f, 0.65f);
                }

                UIOverlayHelper.DrawSolidRect(box, bg);
                if (hasDualHeader)
                {
                    float halfW = Mathf.Round(box.width * 0.5f);
                    UIOverlayHelper.DrawSolidRect(new Rect(box.x, box.y, halfW, box.height), new Color(0.898f, 0.627f, 0.141f, 0.07f));
                    UIOverlayHelper.DrawSolidRect(new Rect(box.x + halfW, box.y, box.width - halfW, box.height), new Color(0.220f, 0.741f, 0.973f, 0.07f));
                }
                UIOverlayHelper.DrawPixelOutline(box, border, 1f, shadow: true);

                float contentTop = box.y;
                float contentH = box.height;
                string singleBadgeText = null;
                float singleBadgeW = 0f;

                if (hasDualHeader)
                {
                    Color amber = new Color(0.898f, 0.627f, 0.141f, 1.0f);
                    Color cyan = new Color(0.220f, 0.741f, 0.973f, 1.0f);
                    Color darkTxt = new Color(0.05f, 0.06f, 0.08f, 1.0f);

                    Rect swapBadge = new Rect(box.x + 5f, box.y + 4f, 66f, 14f);
                    UIOverlayHelper.DrawSolidRect(swapBadge, amber);
                    _swapTagStyle.normal.textColor = darkTxt;
                    GUI.Label(swapBadge, "[A] SWAP", _swapTagStyle);

                    Rect interactBadge = new Rect(box.xMax - 5f - 84f, box.y + 4f, 84f, 14f);
                    UIOverlayHelper.DrawSolidRect(interactBadge, cyan);
                    _swapTagStyle.normal.textColor = darkTxt;
                    GUI.Label(interactBadge, "[Y] INTERACT", _swapTagStyle);

                    float divY = box.y + 21f;
                    UIOverlayHelper.DrawSolidRect(new Rect(box.x + 1f, divY, box.width - 2f, 1f), new Color(0.68f, 0.78f, 0.88f, 0.35f));

                    contentTop = divY + 1f;
                    contentH = box.yMax - contentTop;
                }
                else if (selected && (opt.Available || opt.CanInteract))
                {
                    Color badgeBg;
                    if (canInteract)
                    {
                        singleBadgeText = "INTERACT";
                        badgeBg = new Color(0.220f, 0.741f, 0.973f, 1.0f);
                        singleBadgeW = 60f;
                    }
                    else if (canSwap)
                    {
                        singleBadgeText = "SWAP";
                        badgeBg = new Color(0.898f, 0.627f, 0.141f, 1.0f);
                        singleBadgeW = 38f;
                    }
                    else if (opt.IsWearAction)
                    {
                        singleBadgeText = "EQUIP";
                        badgeBg = new Color(0.35f, 0.95f, 0.60f, 1.0f);
                        singleBadgeW = 42f;
                    }
                    else
                    {
                        singleBadgeText = "PUT";
                        badgeBg = new Color(0.35f, 0.95f, 0.60f, 1.0f);
                        singleBadgeW = 32f;
                    }

                    Rect badgeRect = new Rect(box.xMax - singleBadgeW - 4f, box.y + 4f, singleBadgeW, 14f);
                    UIOverlayHelper.DrawSolidRect(badgeRect, badgeBg);
                    _swapTagStyle.normal.textColor = new Color(0.06f, 0.05f, 0.04f, 1f);
                    GUI.Label(badgeRect, singleBadgeText, _swapTagStyle);
                }

                // Icon slot on left
                Rect iconBox = new Rect(box.x + padX, contentTop + (contentH - iconSize) * 0.5f, iconSize, iconSize);
                UIOverlayHelper.DrawSolidRect(iconBox, new Color(0.09f, 0.10f, 0.13f, 0.95f));
                UIOverlayHelper.DrawPixelOutline(iconBox, new Color(1f, 1f, 1f, selected ? 0.35f : 0.16f), 1f, shadow: false);

                if (opt.Icon != null)
                {
                    UIOverlayHelper.DrawSpriteIcon(
                        new Rect(iconBox.x + 2f, iconBox.y + 2f, iconSize - 4f, iconSize - 4f),
                        opt.Icon,
                        (opt.Available || opt.CanInteract) ? Color.white : new Color(1f, 1f, 1f, 0.55f)
                    );
                }
                else if (selected && opt.Available && !opt.IsOccupied && targetSprite != null)
                {
                    // Ghost preview of target item when hovering an empty slot
                    UIOverlayHelper.DrawSpriteIcon(
                        new Rect(iconBox.x + 2f, iconBox.y + 2f, iconSize - 4f, iconSize - 4f),
                        targetSprite,
                        new Color(0.65f, 1.0f, 0.80f, 0.45f)
                    );
                }

                // Text block right of icon
                float tx = iconBox.xMax + 8f;
                float tw = box.xMax - padX - tx;
                float titleMaxW = (singleBadgeText != null) ? Mathf.Max(60f, tw - (singleBadgeW + 4f)) : tw;
                GUIContent titleContent = new GUIContent(opt.Title);
                GUIContent subContent = new GUIContent(opt.Subtitle);
                float tH = _titleStyle.CalcHeight(titleContent, titleMaxW);
                float sH = _subtitleStyle.CalcHeight(subContent, tw);
                float totalTH = tH + 2f + sH;
                float ty = contentTop + (contentH - totalTH) * 0.5f;

                _titleStyle.normal.textColor = (!opt.Available && !opt.CanInteract)
                    ? new Color(0.95f, 0.48f, 0.48f)
                    : (hasDualHeader
                        ? Color.white
                        : (!opt.Available && opt.CanInteract
                            ? (selected ? new Color(0.65f, 0.95f, 1.0f) : Color.white)
                            : (selected && opt.IsOccupied ? new Color(1.0f, 0.85f, 0.45f) : Color.white)));
                GUI.Label(new Rect(tx, ty, titleMaxW, tH), titleContent, _titleStyle);

                _subtitleStyle.normal.textColor = (!opt.Available && !opt.CanInteract)
                    ? new Color(0.85f, 0.50f, 0.50f)
                    : (hasDualHeader
                        ? new Color(0.84f, 0.90f, 0.94f)
                        : (!opt.Available && opt.CanInteract
                            ? new Color(0.68f, 0.86f, 0.92f)
                            : (opt.IsOccupied ? new Color(0.95f, 0.80f, 0.55f) : new Color(0.72f, 0.82f, 0.76f))));
                GUI.Label(new Rect(tx, ty + tH + 2f, tw, sH), subContent, _subtitleStyle);
            }
        }

        private static Vector2 GetRectEdgePoint(Rect rect, Vector2 dir)
        {
            float hx = rect.width * 0.5f;
            float hy = rect.height * 0.5f;
            float tx = Mathf.Abs(dir.x) > 0.0001f ? hx / Mathf.Abs(dir.x) : float.MaxValue;
            float ty = Mathf.Abs(dir.y) > 0.0001f ? hy / Mathf.Abs(dir.y) : float.MaxValue;
            return rect.center + dir * Mathf.Min(tx, ty);
        }
    }
}
