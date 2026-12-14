using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    /// <summary>
    /// Modern native UnityEngine.UI (UIKit glassmorphism) Character / Operator & Gunsmith Editor.
    /// Accessible from Main Menu ("МОЙ БОЕЦ"), Pause Menu ("МОЙ БОЕЦ"), or in-battle [Shift+F10].
    /// </summary>
    public sealed class OperatorLoadoutUI : MonoBehaviour
    {
        public static OperatorLoadoutUI Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.rootCanvas != null && Instance.rootCanvas.gameObject.activeSelf;

        private static readonly Color BgDark = new Color(0.055f, 0.065f, 0.082f, 0.96f);
        private static readonly Color CardBg = new Color(1f, 1f, 1f, 0.045f);
        private static readonly Color CardSelected = new Color(0.20f, 0.62f, 0.96f, 0.24f);
        private static readonly Color AccentBlue = new Color(0.24f, 0.68f, 1.00f, 1f);
        private static readonly Color AccentGreen = new Color(0.22f, 0.82f, 0.48f, 1f);
        private static readonly Color AccentAmber = new Color(0.98f, 0.72f, 0.22f, 1f);
        private static readonly Color AccentRed = new Color(0.95f, 0.34f, 0.32f, 1f);
        private static readonly Color MutedText = new Color(0.68f, 0.73f, 0.80f, 1f);

        private static readonly string[] CallsignPresets =
        {
            "ПРИЗРАК-01", "ТЕНЬ-02", "СОКОЛ-03", "МОЛОТ-04", "БАСТИОН-05",
            "АЛЬФА-1", "ВАРЯГ-07", "БЕРКУТ-09", "ШТОРМ-11", "КОМАНДОР"
        };

        private static readonly string[] ThermalPaletteNamesRu =
        {
            "Белый горячий (White-Hot)",
            "Чёрный горячий (Black-Hot)",
            "Янтарный (Iron-Amber)"
        };

        private static readonly string[] WeaponFilterLabels =
        {
            "Все", "Автоматы", "ПП", "Снайпер", "Пулемёты", "Дробовики"
        };

        private Canvas rootCanvas;
        private RectTransform panelRoot;
        private RectTransform leftBody;
        private RectTransform rightBody;
        private int activeTab = 0;          // 0=Боец, 1=Оружие, 2=Обвес, 3=Снаряжение
        private int weaponFilter = 0;       // 0=Все, 1=Rifle, 2=SMG, 3=Sniper, 4=MG, 5=Shotgun
        private string statusToast = "";
        private float statusToastUntil;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (rootCanvas != null) Destroy(rootCanvas.gameObject);
            if (Instance == this) Instance = null;
        }

        public static void Open()
        {
            if (Instance == null) return;
            Instance.ShowInternal();
        }

        public static void Close()
        {
            if (Instance == null) return;
            Instance.HideInternal();
        }

        public static void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        public static void SetTabForAudit(int tabIndex)
        {
            if (Instance == null) return;
            Instance.activeTab = Mathf.Clamp(tabIndex, 0, 3);
            if (!IsOpen) Instance.ShowInternal();
            else Instance.RebuildContent();
        }

        private void Update()
        {
            if (!IsOpen) return;

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                HideInternal();
            }
        }

        private void ShowInternal()
        {
            try
            {
                if (rootCanvas == null)
                {
                    BuildShell();
                }
                rootCanvas.gameObject.SetActive(true);
                RebuildContent();
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("OperatorLoadoutUI.Show", ex);
            }
        }

        private void HideInternal()
        {
            if (rootCanvas != null)
            {
                rootCanvas.gameObject.SetActive(false);
            }
            OperatorLoadoutSystem.Instance?.Save();
        }

        private void BuildShell()
        {
            rootCanvas = UIKit.Canvas(transform, "OperatorLoadoutEditorCanvas", 88);
            RectTransform canvasRt = (RectTransform)rootCanvas.transform;

            // Full-screen dim backdrop
            Image dim = UIKit.Plain(canvasRt, "DimBackdrop", new Color(0.01f, 0.015f, 0.025f, 0.78f));
            dim.raycastTarget = true;
            UIKit.Fill(dim.rectTransform);

            // Main frosted-glass window
            Image mainImg = UIKit.Box(canvasRt, "OperatorWindow", BgDark);
            UIKit.Glass(mainImg, new Color(0.28f, 0.36f, 0.46f, 1f), true);
            mainImg.raycastTarget = true;

            panelRoot = mainImg.rectTransform;
            panelRoot.anchorMin = new Vector2(0.5f, 0.5f);
            panelRoot.anchorMax = new Vector2(0.5f, 0.5f);
            panelRoot.pivot = new Vector2(0.5f, 0.5f);
            panelRoot.anchoredPosition = Vector2.zero;
            panelRoot.sizeDelta = new Vector2(1240f, 800f);

            // Top accent line
            Image topLine = UIKit.Box(panelRoot, "TopAccentLine", AccentBlue, UIKit.Pill);
            UIKit.Place(topLine.rectTransform, new Vector2(0f, 1f), new Vector2(24f, -4f), new Vector2(1192f, 3f));

            rootCanvas.gameObject.SetActive(false);
        }

        private void RebuildContent()
        {
            if (panelRoot == null || OperatorLoadoutSystem.Instance == null) return;

            // Clear dynamic children except TopAccentLine
            for (int i = panelRoot.childCount - 1; i >= 0; i--)
            {
                Transform ch = panelRoot.GetChild(i);
                if (ch != null && ch.name != "TopAccentLine")
                {
                    Destroy(ch.gameObject);
                }
            }

            OperatorLoadoutSystem sys = OperatorLoadoutSystem.Instance;
            OperatorPresetStoreData store = sys.Store;
            OperatorProfile p = sys.ActiveProfile;
            bool inBattle = BattleDirector.Instance != null;

            // 1. Header bar
            UIKit.Place(
                UIKit.Label(panelRoot, "РЕДАКТОР СВОЕГО БОЙЦА", 24, UIKit.Text, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(28f, -18f), new Vector2(440f, 34f));

            UIKit.Place(
                UIKit.Label(panelRoot, "ПЕРСОНАЖ · ОРУЖИЕ · ОБВЕС · СНАРЯЖЕНИЕ", 12, MutedText, TextAnchor.MiddleLeft, false).rectTransform,
                new Vector2(0f, 1f), new Vector2(28f, -50f), new Vector2(440f, 20f));

            // 5 Preset slot pills in top header
            float slotX = 480f;
            for (int s = 0; s < OperatorLoadoutModel.PresetSlotCount; s++)
            {
                int slotIdx = s;
                bool active = store.ActiveSlot == s;
                var slotBtn = UIKit.MakeButton(
                    panelRoot,
                    $"СЛОТ {s + 1}",
                    "",
                    active ? AccentBlue : MutedText,
                    () =>
                    {
                        sys.SelectSlot(slotIdx);
                        RebuildContent();
                    },
                    13);
                RectTransform rt = (RectTransform)slotBtn.Button.transform;
                UIKit.Place(rt, new Vector2(0f, 1f), new Vector2(slotX, -22f), new Vector2(96f, 36f));
                if (active)
                {
                    Image bg = slotBtn.Button.GetComponent<Image>();
                    if (bg != null) bg.color = CardSelected;
                }
                slotX += 104f;
            }

            // Reset slot & Close buttons
            var resetBtn = UIKit.MakeButton(panelRoot, "Сброс", "restart", AccentAmber, () =>
            {
                sys.ResetActiveSlotToDefault();
                SetToast("Слот сброшен к базовому шаблону");
                RebuildContent();
            }, 13);
            UIKit.Place((RectTransform)resetBtn.Button.transform, new Vector2(1f, 1f), new Vector2(-132f, -22f), new Vector2(106f, 36f));

            var closeBtn = UIKit.MakeButton(panelRoot, "", "close", MutedText, HideInternal, 15);
            UIKit.Place((RectTransform)closeBtn.Button.transform, new Vector2(1f, 1f), new Vector2(-24f, -22f), new Vector2(40f, 36f));

            // 2. Category Tabs (Left side: 760px wide)
            string[] tabLabels = { "1. БОЕЦ", "2. ОРУЖИЕ", "3. ОБВЕС", "4. СНАРЯЖЕНИЕ" };
            float tabX = 28f;
            for (int t = 0; t < tabLabels.Length; t++)
            {
                int tabIdx = t;
                bool isSel = activeTab == t;
                var tb = UIKit.MakeButton(panelRoot, tabLabels[t], "", isSel ? AccentGreen : MutedText, () =>
                {
                    activeTab = tabIdx;
                    RebuildContent();
                }, 14);
                UIKit.Place((RectTransform)tb.Button.transform, new Vector2(0f, 1f), new Vector2(tabX, -82f), new Vector2(182f, 40f));
                if (isSel)
                {
                    Image bg = tb.Button.GetComponent<Image>();
                    if (bg != null) bg.color = new Color(0.16f, 0.56f, 0.34f, 0.28f);
                }
                tabX += 190f;
            }

            // 3. Left scrollable content frame (760 x 636)
            Image leftFrame = UIKit.Box(panelRoot, "LeftFrame", new Color(0f, 0f, 0f, 0.22f));
            UIKit.Place(leftFrame.rectTransform, new Vector2(0f, 1f), new Vector2(28f, -134f), new Vector2(760f, 636f));
            leftFrame.raycastTarget = true;
            leftFrame.gameObject.AddComponent<RectMask2D>();

            leftBody = UIKit.Node(leftFrame.transform, "LeftContent");
            leftBody.anchorMin = new Vector2(0f, 1f);
            leftBody.anchorMax = new Vector2(1f, 1f);
            leftBody.pivot = new Vector2(0.5f, 1f);
            leftBody.anchoredPosition = Vector2.zero;

            ScrollRect sr = leftFrame.gameObject.AddComponent<ScrollRect>();
            sr.content = leftBody;
            sr.viewport = leftFrame.rectTransform;
            sr.horizontal = false;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 48f;
            sr.inertia = true;

            Image scrollBg = leftBody.gameObject.AddComponent<Image>();
            scrollBg.color = new Color(0f, 0f, 0f, 0f);
            scrollBg.raycastTarget = true;

            float contentH = 0f;
            switch (activeTab)
            {
                case 0: contentH = BuildTabOperator(leftBody, p, sys); break;
                case 1: contentH = BuildTabWeapons(leftBody, p, sys); break;
                case 2: contentH = BuildTabGunsmith(leftBody, p, sys); break;
                case 3: contentH = BuildTabGear(leftBody, p, sys); break;
            }
            leftBody.sizeDelta = new Vector2(0f, Mathf.Max(636f, contentH + 20f));

            // 4. Right Dossier & Stats Card (404 x 688)
            Image rightCard = UIKit.Box(panelRoot, "RightDossier", new Color(0.08f, 0.10f, 0.13f, 0.90f));
            UIKit.Place(rightCard.rectTransform, new Vector2(1f, 1f), new Vector2(-28f, -82f), new Vector2(404f, 688f));
            rightBody = rightCard.rectTransform;
            BuildRightDossier(rightBody, p, sys, inBattle);

            UIKit.ApplyFont(panelRoot);
        }

        private float BuildTabOperator(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys)
        {
            float y = -16f;

            // Callsign selector
            y = AddSectionTitle(parent, y, "ПОЗЫВНОЙ БОЙЦА");
            float cx = 16f;
            for (int i = 0; i < CallsignPresets.Length; i++)
            {
                string cs = CallsignPresets[i];
                bool sel = string.Equals(p.Callsign, cs, StringComparison.OrdinalIgnoreCase);
                var btn = UIKit.MakeButton(parent, cs, "", sel ? AccentBlue : UIKit.Text, () =>
                {
                    p.Callsign = cs;
                    sys.Save();
                    RebuildContent();
                }, 13);
                UIKit.Place((RectTransform)btn.Button.transform, new Vector2(0f, 1f), new Vector2(cx, y), new Vector2(140f, 36f));
                if (sel) TintButton(btn.Button, CardSelected);
                cx += 146f;
                if ((i + 1) % 5 == 0)
                {
                    cx = 16f;
                    y -= 44f;
                }
            }
            y -= 10f;

            // Team
            y = AddSectionTitle(parent, y, "СТОРОНА / ОТРЯД");
            for (int t = 0; t < OperatorLoadoutModel.TeamNamesRu.Length; t++)
            {
                int idx = t;
                bool sel = p.Team == idx;
                Color c = idx == 0 ? AccentBlue : AccentRed;
                var btn = UIKit.MakeButton(parent, OperatorLoadoutModel.TeamNamesRu[t], "team", sel ? c : MutedText, () =>
                {
                    p.Team = idx;
                    sys.Save();
                    RebuildContent();
                }, 14);
                UIKit.Place((RectTransform)btn.Button.transform, new Vector2(0f, 1f), new Vector2(16f + idx * 366f, y), new Vector2(356f, 44f));
                if (sel) TintButton(btn.Button, new Color(c.r, c.g, c.b, 0.24f));
            }
            y -= 58f;

            // Role
            y = AddSectionTitle(parent, y, "СПЕЦИАЛИЗАЦИЯ / КЛАСС");
            float rx = 16f;
            for (int r = 0; r < OperatorLoadoutModel.RoleNamesRu.Length; r++)
            {
                int idx = r;
                bool sel = p.RoleIndex == idx;
                var btn = UIKit.MakeButton(parent, OperatorLoadoutModel.RoleNamesRu[r], "", sel ? AccentGreen : UIKit.Text, () =>
                {
                    p.RoleIndex = idx;
                    sys.Save();
                    RebuildContent();
                }, 13);
                UIKit.Place((RectTransform)btn.Button.transform, new Vector2(0f, 1f), new Vector2(rx, y), new Vector2(176f, 38f));
                if (sel) TintButton(btn.Button, new Color(0.18f, 0.65f, 0.38f, 0.26f));
                rx += 183f;
                if ((r + 1) % 4 == 0)
                {
                    rx = 16f;
                    y -= 46f;
                }
            }
            if (OperatorLoadoutModel.RoleNamesRu.Length % 4 != 0) y -= 46f;
            y -= 8f;

            // Uniform Camo
            y = AddSectionTitle(parent, y, "КАМУФЛЯЖ И РАСЦВЕТКА ФОРМЫ");
            float ux = 16f;
            for (int c = 0; c < OperatorLoadoutModel.CamoNamesRu.Length; c++)
            {
                int idx = c;
                bool sel = p.CamoIndex == idx;
                var btn = UIKit.MakeButton(parent, OperatorLoadoutModel.CamoNamesRu[c], "", sel ? AccentBlue : UIKit.Text, () =>
                {
                    p.CamoIndex = idx;
                    sys.Save();
                    RebuildContent();
                }, 13);
                RectTransform brt = (RectTransform)btn.Button.transform;
                UIKit.Place(brt, new Vector2(0f, 1f), new Vector2(ux, y), new Vector2(236f, 40f));
                if (sel) TintButton(btn.Button, CardSelected);

                Image swatch = UIKit.Box(brt, "Swatch", OperatorLoadoutSystem.GetCamoPreviewColor(idx));
                UIKit.Place(swatch.rectTransform, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(14f, 22f));

                ux += 244f;
                if ((c + 1) % 3 == 0)
                {
                    ux = 16f;
                    y -= 48f;
                }
            }
            y -= 8f;

            // Armor Tier
            y = AddSectionTitle(parent, y, "КЛАСС БРОНЕЗАЩИТЫ");
            for (int a = 0; a < OperatorLoadoutModel.ArmorNamesRu.Length; a++)
            {
                int idx = a;
                bool sel = p.ArmorTier == idx;
                var btn = UIKit.MakeButton(parent, OperatorLoadoutModel.ArmorNamesRu[a], "", sel ? AccentAmber : UIKit.Text, () =>
                {
                    p.ArmorTier = idx;
                    sys.Save();
                    RebuildContent();
                }, 13);
                UIKit.Place((RectTransform)btn.Button.transform, new Vector2(0f, 1f), new Vector2(16f + (a % 2) * 366f, y), new Vector2(356f, 40f));
                if (sel) TintButton(btn.Button, new Color(0.95f, 0.68f, 0.18f, 0.24f));
                if (a % 2 == 1) y -= 48f;
            }
            y -= 10f;

            // Auto-spawn toggle
            y = AddToggleRow(
                parent, y,
                "Автоматически спавнить моего бойца при старте боя",
                "Если выключено - нажмите [F10] в любой момент боя, чтобы зайти за своего бойца",
                p.AutoSpawnOnBattleStart,
                val =>
                {
                    p.AutoSpawnOnBattleStart = val;
                    sys.Save();
                    RebuildContent();
                });

            return Mathf.Abs(y);
        }

        private float BuildTabWeapons(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys)
        {
            float y = -16f;

            // Filter bar
            y = AddSectionTitle(parent, y, "ОСНОВНОЕ ОРУЖИЕ (3D-ПАКИ + SCULTA)");
            float fx = 16f;
            for (int f = 0; f < WeaponFilterLabels.Length; f++)
            {
                int idx = f;
                bool sel = weaponFilter == idx;
                var fb = UIKit.MakeButton(parent, WeaponFilterLabels[f], "", sel ? AccentBlue : MutedText, () =>
                {
                    weaponFilter = idx;
                    RebuildContent();
                }, 12);
                UIKit.Place((RectTransform)fb.Button.transform, new Vector2(0f, 1f), new Vector2(fx, y), new Vector2(118f, 32f));
                if (sel) TintButton(fb.Button, CardSelected);
                fx += 122f;
            }
            y -= 44f;

            // Weapon grid (2 columns)
            WeaponDef[] all = WeaponCatalog.All ?? Array.Empty<WeaponDef>();
            int col = 0;
            for (int i = 0; i < all.Length; i++)
            {
                WeaponDef w = all[i];
                if (w == null || w.Class == WeaponClass.Pistol || w.Class == WeaponClass.Launcher) continue;
                if (!MatchesWeaponFilter(w, weaponFilter)) continue;

                string wid = w.Id;
                bool sel = string.Equals(p.PrimaryWeaponId, wid, StringComparison.OrdinalIgnoreCase);

                Image card = UIKit.Box(parent, "WpnCard_" + wid, sel ? CardSelected : CardBg);
                UIKit.Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(16f + col * 366f, y), new Vector2(356f, 64f));

                UIKit.Place(
                    UIKit.Label(card.transform, w.Name, 14, sel ? AccentBlue : UIKit.Text, TextAnchor.MiddleLeft, true).rectTransform,
                    new Vector2(0f, 1f), new Vector2(12f, -8f), new Vector2(236f, 22f));

                UIKit.Place(
                    UIKit.Label(card.transform, $"{w.Caliber} · {w.Rpm:0} в/м · {w.Magazine} патр.", 11, MutedText, TextAnchor.MiddleLeft, false).rectTransform,
                    new Vector2(0f, 1f), new Vector2(12f, -34f), new Vector2(236f, 20f));

                var pickBtn = UIKit.MakeButton(card.transform, sel ? "ВЫБРАНО" : "ВЫБРАТЬ", "", sel ? AccentGreen : UIKit.Text, () =>
                {
                    p.PrimaryWeaponId = wid;
                    sys.Save();
                    RebuildContent();
                }, 12);
                UIKit.Place((RectTransform)pickBtn.Button.transform, new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(96f, 34f));

                col++;
                if (col >= 2)
                {
                    col = 0;
                    y -= 72f;
                }
            }
            if (col != 0) y -= 72f;
            y -= 10f;

            // Sidearm selection
            y = AddSectionTitle(parent, y, "ВТОРИЧНОЕ ОРУЖИЕ (ПИСТОЛЕТ)");
            float sx = 16f;
            for (int i = 0; i < OperatorLoadoutModel.SidearmIds.Length; i++)
            {
                string sid = OperatorLoadoutModel.SidearmIds[i];
                bool sel = string.Equals(p.SidearmWeaponId, sid, StringComparison.OrdinalIgnoreCase);
                var sb = UIKit.MakeButton(parent, OperatorLoadoutModel.SidearmNamesRu[i], "", sel ? AccentGreen : UIKit.Text, () =>
                {
                    p.SidearmWeaponId = sid;
                    sys.Save();
                    RebuildContent();
                }, 12);
                UIKit.Place((RectTransform)sb.Button.transform, new Vector2(0f, 1f), new Vector2(sx, y), new Vector2(236f, 36f));
                if (sel) TintButton(sb.Button, new Color(0.18f, 0.65f, 0.38f, 0.26f));
                sx += 244f;
                if ((i + 1) % 3 == 0)
                {
                    sx = 16f;
                    y -= 44f;
                }
            }
            if (OperatorLoadoutModel.SidearmIds.Length % 3 != 0) y -= 44f;
            y -= 8f;

            // Weapon Finish
            y = AddSectionTitle(parent, y, "ПОКРЫТИЕ / ОКРАСКА ОРУЖИЯ");
            float wx = 16f;
            for (int i = 0; i < OperatorLoadoutModel.WeaponFinishNamesRu.Length; i++)
            {
                int idx = i;
                bool sel = p.WeaponFinishIndex == idx;
                var wb = UIKit.MakeButton(parent, OperatorLoadoutModel.WeaponFinishNamesRu[i], "", sel ? AccentAmber : UIKit.Text, () =>
                {
                    p.WeaponFinishIndex = idx;
                    sys.Save();
                    RebuildContent();
                }, 12);
                UIKit.Place((RectTransform)wb.Button.transform, new Vector2(0f, 1f), new Vector2(wx, y), new Vector2(236f, 36f));
                if (sel) TintButton(wb.Button, new Color(0.95f, 0.68f, 0.18f, 0.24f));
                wx += 244f;
                if ((i + 1) % 3 == 0)
                {
                    wx = 16f;
                    y -= 44f;
                }
            }

            return Mathf.Abs(y);
        }

        private float BuildTabGunsmith(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys)
        {
            float y = -16f;

            // Optics (13 options)
            y = AddSectionTitle(parent, y, "ОПТИКА И КОЛЛИМАТОРЫ");
            int col = 0;
            for (int i = 0; i < AttachmentCatalog.Optics.Length; i++)
            {
                int idx = i;
                OpticSpec spec = AttachmentCatalog.Optics[i];
                bool sel = p.Optic == idx;
                var btn = UIKit.MakeButton(parent, spec.NameRu, "", sel ? AccentBlue : UIKit.Text, () =>
                {
                    p.Optic = idx;
                    sys.Save();
                    RebuildContent();
                }, 12);
                UIKit.Place((RectTransform)btn.Button.transform, new Vector2(0f, 1f), new Vector2(16f + col * 366f, y), new Vector2(356f, 36f));
                if (sel) TintButton(btn.Button, CardSelected);
                col++;
                if (col >= 2) { col = 0; y -= 42f; }
            }
            if (col != 0) y -= 42f;
            y -= 8f;

            // Muzzle
            y = AddSectionTitle(parent, y, "ДУЛЬНЫЕ УСТРОЙСТВА (ГЛУШИТЕЛИ / ДТК)");
            y = AddOptionGrid(parent, y, AttachmentCatalog.MuzzleNamesRu, p.Muzzle, 2, idx =>
            {
                p.Muzzle = idx;
                sys.Save();
                RebuildContent();
            });

            // Grip
            y = AddSectionTitle(parent, y, "ПОДСТВОЛЬНАЯ РУКОЯТЬ И СОШКИ");
            y = AddOptionGrid(parent, y, AttachmentCatalog.GripNamesRu, p.Grip, 2, idx =>
            {
                p.Grip = idx;
                sys.Save();
                RebuildContent();
            });

            // Laser
            y = AddSectionTitle(parent, y, "ЛАЗЕРНЫЙ ЦЕЛЕУКАЗАТЕЛЬ (ЛЦУ)");
            y = AddOptionGrid(parent, y, AttachmentCatalog.LaserNamesRu, p.Laser, 2, idx =>
            {
                p.Laser = idx;
                p.LaserOn = idx > 0;
                sys.Save();
                RebuildContent();
            });

            // Flashlight
            y = AddSectionTitle(parent, y, "ТАКТИЧЕСКИЙ ФОНАРЬ");
            y = AddOptionGrid(parent, y, AttachmentCatalog.FlashlightNamesRu, p.Flashlight, 3, idx =>
            {
                p.Flashlight = idx;
                p.FlashlightOn = idx > 0;
                sys.Save();
                RebuildContent();
            });

            // Mag / Ammo
            y = AddSectionTitle(parent, y, "МАГАЗИН И ТИП БОЕПРИПАСОВ");
            y = AddOptionGrid(parent, y, AttachmentCatalog.MagAmmoNamesRu, p.MagAmmo, 2, idx =>
            {
                p.MagAmmo = idx;
                sys.Save();
                RebuildContent();
            });

            // Thermal Palette (when thermal selected)
            if (p.Optic == (int)OpticType.FLIR_Thermal_2_8x)
            {
                y = AddSectionTitle(parent, y, "ПАЛИТРА ТЕПЛОВИЗОРА FLIR");
                y = AddOptionGrid(parent, y, ThermalPaletteNamesRu, p.ThermalPalette, 3, idx =>
                {
                    p.ThermalPalette = idx;
                    sys.Save();
                    RebuildContent();
                });
            }

            return Mathf.Abs(y);
        }

        private float BuildTabGear(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys)
        {
            float y = -16f;

            y = AddSectionTitle(parent, y, "БОЕКОМПЛЕКТ ГРАНАТ");
            Image gCard = UIKit.Box(parent, "GrenadeCard", CardBg);
            UIKit.Place(gCard.rectTransform, new Vector2(0f, 1f), new Vector2(16f, y), new Vector2(722f, 56f));
            UIKit.Place(
                UIKit.Label(gCard.transform, $"Осколочные / тактические гранаты:  {p.GrenadeCount} шт.", 15, UIKit.Text, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 0.5f), new Vector2(18f, 0f), new Vector2(460f, 30f));

            var minusBtn = UIKit.MakeButton(gCard.transform, "−", "", AccentRed, () =>
            {
                p.GrenadeCount = Math.Max(0, p.GrenadeCount - 1);
                sys.Save();
                RebuildContent();
            }, 20);
            UIKit.Place((RectTransform)minusBtn.Button.transform, new Vector2(1f, 0.5f), new Vector2(-118f, 0f), new Vector2(48f, 36f));

            var plusBtn = UIKit.MakeButton(gCard.transform, "+", "", AccentGreen, () =>
            {
                p.GrenadeCount = Math.Min(6, p.GrenadeCount + 1);
                sys.Save();
                RebuildContent();
            }, 20);
            UIKit.Place((RectTransform)plusBtn.Button.transform, new Vector2(1f, 0.5f), new Vector2(-58f, 0f), new Vector2(48f, 36f));
            y -= 72f;

            y = AddSectionTitle(parent, y, "СПЕЦИАЛЬНОЕ ТАКТИЧЕСКОЕ СНАРЯЖЕНИЕ");

            y = AddToggleRow(parent, y, "Прибор ночного видения (ПНВ)", "Активация в бою клавишей [N] - ночной бой и ИК-лазер", p.HasNvg, v =>
            {
                p.HasNvg = v; sys.Save(); RebuildContent();
            });
            y = AddToggleRow(parent, y, "Подствольный гранатомёт ГП-25", "Выстрел ВОГ-25 в бою по клавише [U]", p.HasUnderbarrelGp25, v =>
            {
                p.HasUnderbarrelGp25 = v; sys.Save(); RebuildContent();
            });
            y = AddToggleRow(parent, y, "Штурмовой баллистический щит", "Автоматически экипируется при спавне ([J] - убрать/достать)", p.HasRiotShield, v =>
            {
                p.HasRiotShield = v; sys.Save(); RebuildContent();
            });
            y = AddToggleRow(parent, y, "Ударный FPV-дрон камикадзе", "Запуск и управление FPV в бою клавишей [F8]", p.HasFpvDrone, v =>
            {
                p.HasFpvDrone = v; sys.Save(); RebuildContent();
            });
            y = AddToggleRow(parent, y, "Переносной ПТРК (Корнет / Javelin)", "Запуск противотанковой ракеты по технике клавишей [F9]", p.HasAtgm, v =>
            {
                p.HasAtgm = v; sys.Save(); RebuildContent();
            });

            return Mathf.Abs(y);
        }

        private void BuildRightDossier(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys, bool inBattle)
        {
            float y = -18f;

            // Header badge
            Color teamCol = p.Team == 0 ? AccentBlue : AccentRed;
            Image badge = UIKit.Box(parent, "Badge", new Color(teamCol.r, teamCol.g, teamCol.b, 0.16f));
            UIKit.Place(badge.rectTransform, new Vector2(0f, 1f), new Vector2(18f, y), new Vector2(368f, 84f));

            Image camoSwatch = UIKit.Box(badge.transform, "CamoBox", OperatorLoadoutSystem.GetCamoPreviewColor(p.CamoIndex));
            UIKit.Place(camoSwatch.rectTransform, new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(10f, 58f));

            UIKit.Place(
                UIKit.Label(badge.transform, p.Callsign, 22, UIKit.Text, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(36f, -12f), new Vector2(316f, 30f));

            string sub = $"{OperatorLoadoutModel.TeamNamesRu[p.Team]}  ·  {OperatorLoadoutModel.RoleNamesRu[p.RoleIndex]}";
            UIKit.Place(
                UIKit.Label(badge.transform, sub, 12, teamCol, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(36f, -44f), new Vector2(316f, 20f));

            UIKit.Place(
                UIKit.Label(badge.transform, OperatorLoadoutModel.CamoNamesRu[p.CamoIndex], 11, MutedText, TextAnchor.MiddleLeft, false).rectTransform,
                new Vector2(0f, 1f), new Vector2(36f, -62f), new Vector2(316f, 16f));

            y -= 98f;

            // Weapon & Attachments Summary
            WeaponDef wDef = OperatorLoadoutSystem.FindWeaponDef(p.PrimaryWeaponId);
            OperatorStatSummary stats = wDef != null
                ? OperatorLoadoutModel.EvaluateStats(p, wDef.MuzzleVelocity, wDef.Recoil, wDef.Dispersion, wDef.Mass, wDef.Suppressed)
                : OperatorLoadoutModel.EvaluateStats(p);

            Image wBox = UIKit.Box(parent, "WeaponSummary", CardBg);
            UIKit.Place(wBox.rectTransform, new Vector2(0f, 1f), new Vector2(18f, y), new Vector2(368f, 168f));

            UIKit.Place(
                UIKit.Label(wBox.transform, wDef != null ? wDef.Name : p.PrimaryWeaponId, 17, AccentAmber, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(14f, -10f), new Vector2(340f, 24f));

            string calLine = wDef != null ? $"{wDef.Caliber}  ·  {OperatorLoadoutModel.WeaponFinishNamesRu[p.WeaponFinishIndex]}" : "";
            UIKit.Place(
                UIKit.Label(wBox.transform, calLine, 12, MutedText, TextAnchor.MiddleLeft, false).rectTransform,
                new Vector2(0f, 1f), new Vector2(14f, -34f), new Vector2(340f, 18f));

            string attSummary =
                $"Прицел: {AttachmentCatalog.GetOptic((OpticType)p.Optic).NameRu}\n" +
                $"Дуло: {AttachmentCatalog.MuzzleNamesRu[p.Muzzle]}\n" +
                $"Рукоять: {AttachmentCatalog.GripNamesRu[p.Grip]}  ·  ЛЦУ: {AttachmentCatalog.LaserNamesRu[p.Laser]}\n" +
                $"Боеприпас: {AttachmentCatalog.MagAmmoNamesRu[p.MagAmmo]}\n" +
                $"Пистолет: {p.SidearmWeaponId.ToUpperInvariant()}  ·  Гранаты: {p.GrenadeCount} шт.  ·  HP: {stats.EffectiveMaxHp:0}";
            Text attTxt = UIKit.Label(wBox.transform, attSummary, 12, UIKit.Text, TextAnchor.UpperLeft, false);
            attTxt.lineSpacing = 1.28f;
            UIKit.Place(attTxt.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -58f), new Vector2(342f, 102f));

            y -= 184f;

            // 5 Live Stat Bars with attachment deltas
            UIKit.Place(
                UIKit.Label(parent, "ХАРАКТЕРИСТИКИ СБОРКИ", 12, MutedText, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(18f, y), new Vector2(368f, 20f));
            y -= 26f;

            y = AddStatBar(parent, y, "Огневая мощь", stats.Firepower, 0f, AccentAmber);
            y = AddStatBar(parent, y, "Контроль отдачи", stats.RecoilControl, stats.RecoilDelta, AccentBlue);
            y = AddStatBar(parent, y, "Точность", stats.Accuracy, stats.AccuracyDelta, AccentGreen);
            y = AddStatBar(parent, y, "Скрытность", stats.Stealth, stats.StealthDelta, new Color(0.65f, 0.48f, 0.98f, 1f));
            y = AddStatBar(parent, y, "Эргономика", stats.Ergonomics, stats.ErgoDelta, new Color(0.24f, 0.84f, 0.82f, 1f));

            y -= 8f;

            // Active Gear pills summary
            var gearList = new List<string>(5);
            if (p.HasNvg) gearList.Add("ПНВ");
            if (p.HasUnderbarrelGp25) gearList.Add("ГП-25");
            if (p.HasRiotShield) gearList.Add("Щит");
            if (p.HasFpvDrone) gearList.Add("FPV");
            if (p.HasAtgm) gearList.Add("ПТРК");
            string gearStr = gearList.Count > 0 ? ("Снаряжение: " + string.Join(" · ", gearList)) : "Спецснаряжение не выбрано";
            UIKit.Place(
                UIKit.Label(parent, gearStr, 12, AccentGreen, TextAnchor.MiddleLeft, false).rectTransform,
                new Vector2(0f, 1f), new Vector2(18f, y), new Vector2(368f, 22f));

            // Toast notification if recent
            if (!string.IsNullOrEmpty(statusToast) && Time.unscaledTime < statusToastUntil)
            {
                UIKit.Place(
                    UIKit.Label(parent, statusToast, 12, AccentGreen, TextAnchor.MiddleCenter, true).rectTransform,
                    new Vector2(0.5f, 0f), new Vector2(0f, 134f), new Vector2(368f, 22f));
            }

            // Bottom Action Buttons
            if (inBattle)
            {
                var spawnBtn = UIKit.MakeButton(parent, "В БОЙ ЗА СВОЕГО БОЙЦА [F10]", "play", AccentGreen, () =>
                {
                    sys.Save();
                    HideInternal();
                    sys.SpawnAndPossessOperator();
                }, 15, big: true);
                UIKit.Place((RectTransform)spawnBtn.Button.transform, new Vector2(0.5f, 0f), new Vector2(0f, 76f), new Vector2(368f, 52f));
                TintButton(spawnBtn.Button, new Color(0.16f, 0.56f, 0.34f, 0.45f));

                var applyBtn = UIKit.MakeButton(parent, "Применить к текущему бойцу", "", AccentBlue, () =>
                {
                    sys.Save();
                    HideInternal();
                    sys.ApplyToCurrentOrSpawn();
                }, 13);
                UIKit.Place((RectTransform)applyBtn.Button.transform, new Vector2(0.5f, 0f), new Vector2(0f, 24f), new Vector2(368f, 40f));
            }
            else
            {
                var saveBtn = UIKit.MakeButton(parent, "СОХРАНИТЬ ПРОФИЛЬ", "play", AccentGreen, () =>
                {
                    sys.Save();
                    SetToast($"Профиль «{p.Callsign}» сохранён! В бою нажмите [F10]");
                    RebuildContent();
                }, 16, big: true);
                UIKit.Place((RectTransform)saveBtn.Button.transform, new Vector2(0.5f, 0f), new Vector2(0f, 68f), new Vector2(368f, 54f));
                TintButton(saveBtn.Button, new Color(0.16f, 0.56f, 0.34f, 0.45f));

                Text hint = UIKit.Label(parent, "Запусти любую миссию или песочницу и нажми [F10],\nчтобы сразу играть за своего настроенного бойца!", 12, MutedText, TextAnchor.MiddleCenter, false);
                hint.lineSpacing = 1.2f;
                UIKit.Place(hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 20f), new Vector2(368f, 38f));
            }
        }

        private float AddStatBar(RectTransform parent, float y, string label, float value, float delta, Color barColor)
        {
            UIKit.Place(
                UIKit.Label(parent, label, 12, UIKit.Text, TextAnchor.MiddleLeft, false).rectTransform,
                new Vector2(0f, 1f), new Vector2(18f, y), new Vector2(180f, 18f));

            string deltaStr = "";
            if (delta > 0.5f) deltaStr = $" (+{delta:0})";
            else if (delta < -0.5f) deltaStr = $" ({delta:0})";
            Color valCol = delta > 0.5f ? AccentGreen : (delta < -0.5f ? AccentRed : MutedText);

            UIKit.Place(
                UIKit.Label(parent, $"{value:0}/100{deltaStr}", 12, valCol, TextAnchor.MiddleRight, true).rectTransform,
                new Vector2(1f, 1f), new Vector2(-18f, y), new Vector2(160f, 18f));

            Image track = UIKit.Box(parent, "Track_" + label, new Color(1f, 1f, 1f, 0.08f));
            UIKit.Place(track.rectTransform, new Vector2(0f, 1f), new Vector2(18f, y - 20f), new Vector2(368f, 8f));

            float fillW = Mathf.Clamp(value / 100f, 0.03f, 1f) * 368f;
            Image fill = UIKit.Box(track.transform, "Fill", barColor);
            UIKit.Place(fill.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(fillW, 8f));

            return y - 38f;
        }

        private float AddSectionTitle(RectTransform parent, float y, string title)
        {
            UIKit.Place(
                UIKit.Label(parent, title, 12, AccentBlue, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(16f, y), new Vector2(720f, 22f));
            return y - 28f;
        }

        private float AddOptionGrid(RectTransform parent, float y, string[] labels, int selectedIdx, int cols, Action<int> onPick)
        {
            float w = cols == 3 ? 236f : 356f;
            float stepX = cols == 3 ? 244f : 366f;
            int col = 0;
            for (int i = 0; i < labels.Length; i++)
            {
                int idx = i;
                bool sel = selectedIdx == idx;
                var btn = UIKit.MakeButton(parent, labels[i], "", sel ? AccentBlue : UIKit.Text, () => onPick(idx), 12);
                UIKit.Place((RectTransform)btn.Button.transform, new Vector2(0f, 1f), new Vector2(16f + col * stepX, y), new Vector2(w, 36f));
                if (sel) TintButton(btn.Button, CardSelected);
                col++;
                if (col >= cols)
                {
                    col = 0;
                    y -= 42f;
                }
            }
            if (col != 0) y -= 42f;
            return y - 8f;
        }

        private float AddToggleRow(RectTransform parent, float y, string title, string desc, bool value, Action<bool> onChanged)
        {
            Image card = UIKit.Box(parent, "Toggle_" + title, value ? new Color(0.16f, 0.56f, 0.34f, 0.16f) : CardBg);
            UIKit.Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(16f, y), new Vector2(722f, 58f));

            UIKit.Place(
                UIKit.Label(card.transform, title, 14, UIKit.Text, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(14f, -8f), new Vector2(560f, 22f));

            UIKit.Place(
                UIKit.Label(card.transform, desc, 11, MutedText, TextAnchor.MiddleLeft, false).rectTransform,
                new Vector2(0f, 1f), new Vector2(14f, -32f), new Vector2(560f, 18f));

            var btn = UIKit.MakeButton(card.transform, value ? "ВКЛ" : "ВЫКЛ", "", value ? AccentGreen : MutedText, () => onChanged(!value), 13);
            UIKit.Place((RectTransform)btn.Button.transform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(96f, 36f));
            if (value) TintButton(btn.Button, new Color(0.16f, 0.56f, 0.34f, 0.34f));

            return y - 66f;
        }

        private static bool MatchesWeaponFilter(WeaponDef w, int filter)
        {
            if (filter == 0) return true;
            switch (filter)
            {
                case 1: return w.Class == WeaponClass.Rifle;
                case 2: return w.Class == WeaponClass.Rifle && (w.Caliber != null && (w.Caliber.Contains("9×") || w.Caliber.Contains("9x") || w.Caliber.Contains(".45") || w.Caliber.Contains("4.6") || w.Caliber.Contains("5.7")));
                case 3: return w.Class == WeaponClass.Marksman;
                case 4: return w.Class == WeaponClass.MachineGun;
                case 5: return w.Class == WeaponClass.Shotgun;
                default: return true;
            }
        }

        private static void TintButton(Button btn, Color c)
        {
            if (btn == null) return;
            Image img = btn.GetComponent<Image>();
            if (img != null) img.color = c;
        }

        private void SetToast(string msg)
        {
            statusToast = msg ?? "";
            statusToastUntil = Time.unscaledTime + 4.0f;
        }
    }
}
