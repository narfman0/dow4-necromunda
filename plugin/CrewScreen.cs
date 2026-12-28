using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gang.Core;
using KingArt.GameCore;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Man = Gang.Core.Fighter;

namespace DoW4Gang
{
    /// <summary>
    /// The crew between fights: F7 in the menus. A canvas of our own, drawn from plain rectangles and text, over campaign.json
    /// beside the DLL. Every button calls the campaign rules and saves.
    /// </summary>
    internal static class CrewScreen
    {
        const string Me = "crew";
        static readonly Color Back = C(0x14, 0x16, 0x19), Panel = C(0x1f, 0x23, 0x28), Row = C(0x2a, 0x2f, 0x36), Lit = C(0x3a, 0x46, 0x55);
        static readonly Color Text0 = C(0xe8, 0xe4, 0xda), Dim = C(0x93, 0x98, 0x9f), Rust = C(0xd9, 0x7b, 0x32), Good = C(0x7f, 0xb8, 0x8a), Bad = C(0xd0, 0x5f, 0x50), Off = C(0x45, 0x4a, 0x52);
        static readonly List<(string name, RectTransform at, Action act)> Buttons = new List<(string, RectTransform, Action)>();
        static GameObject _root, _page;
        static Campaign _c;
        static Rules _r;
        static string _pick, _said = "";
        static Key _key = Key.F7;
        static bool _failed;

        static Color C(int r, int g, int b) => new Color(r / 255f, g / 255f, b / 255f);
        static string Save => Path.Combine(Plugin.Home, "campaign.json");

        internal static void Bind(BepInEx.Configuration.ConfigFile c)
        {
            var k = c.Bind("Crew", "Key", "F7", "Opens and closes the crew screen in the menus.");
            if (!Enum.TryParse(k.Value, true, out _key)) _key = Key.F7;
        }

        public static void Tick()
        {
            if (_failed) return;
            try
            {
                ScreenTest.Tick();
                var k = Keyboard.current;
                if (k != null && k[_key].wasPressedThisFrame)
                {
                    if (_root != null && _root.activeSelf) Close();
                    else if (InMenu()) Open();
                }

                if (_root == null || !_root.activeSelf) return;
                if (!InMenu())
                {
                    Close();
                    return;
                }

                var m = Mouse.current;
                if (m == null || !m.leftButton.wasPressedThisFrame) return;
                var p = m.position.ReadValue();
                foreach (var b in Buttons)
                {
                    if (!RectTransformUtility.RectangleContainsScreenPoint(b.at, p, null)) continue;
                    b.act();
                    return;
                }
            }
            catch (Exception e)
            {
                _failed = true;
                Plugin.L.LogError("gang: crew screen switched off: " + e);
                if (_root != null) _root.SetActive(false);
            }
        }

        internal static bool InMenu()
        {
            var ui = ServiceLocator.GetService<KingArt.Ui.Public.Services.IUiStateMachine>();
            var id = ui?.CurrentStateId;
            // the logos and the first loading are menus to the game as well: wait until it calls itself ready
            return (id == "IIS" || id == "MainMenu") && !ui.InTransition
                && ServiceLocator.GetService<KingArt.GameCore.ApplicationState.IApplicationStateHandler>().CurrentState == KingArt.GameCore.ApplicationState.ApplicationState.MainMenu
                && ServiceLocator.GetService<KingArt.GameCore.ApplicationSequences.IApplicationSequenceService>().IsDone;
        }

        internal static void Open()
        {
            _r = Files.Rules(Path.Combine(Plugin.Home, "rules.json"));
            if (!File.Exists(Save)) Files.Save(Files.Start(Path.Combine(Plugin.Home, "roster.json"), Environment.TickCount & 0xffff, _r), Save);
            _c = Files.Load(Save);
            _pick = _c.Crews[Me].Fighters.First(f => !f.Dead).Id;
            _said = "";
            if (_root == null)
            {
                _root = new GameObject("gang_crew") { hideFlags = HideFlags.DontUnloadUnusedAsset };
                UnityEngine.Object.DontDestroyOnLoad(_root);
                var c = _root.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 29000;
                var s = _root.AddComponent<CanvasScaler>();
                s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                s.referenceResolution = new Vector2(1920, 1080);
                s.matchWidthOrHeight = 1;
                _root.AddComponent<GraphicRaycaster>(); // the menu below gets no clicks
            }

            _root.SetActive(true);
            Draw();
            Plugin.Note("crew screen open");
        }

        static void Close()
        {
            _root.SetActive(false);
            Plugin.Note("crew screen closed");
        }

        internal static bool Shown => _root != null && _root.activeSelf;

        internal static bool Press(string name)
        {
            if (!Shown) return false;
            if (name == "@perk") name = Buttons.Select(b => b.name).FirstOrDefault(n => n.StartsWith("perk ")) ?? name; // whichever is on offer
            foreach (var b in Buttons)
            {
                if (b.name != name) continue;
                b.act();
                return true;
            }

            return false;
        }

        /// <summary>One change: do it, save it, draw again.</summary>
        static void Do(Func<bool> what, string said)
        {
            if (what())
            {
                Files.Save(_c, Save);
                _said = said;
            }

            Draw();
        }

        // ---- drawing: x and y from the top left of a 1920 x 1080 page

        static RectTransform Box(float x, float y, float w, float h, Color c)
        {
            var go = new GameObject("box");
            go.transform.SetParent(_page.transform, false);
            var i = go.AddComponent<Image>();
            i.color = c;
            return Put(i.rectTransform, x, y, w, h);
        }

        static RectTransform Put(RectTransform r, float x, float y, float w, float h)
        {
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0, 1);
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(w, h);
            return r;
        }

        static void Say(string s, float x, float y, float w, float h, float size, Color c, bool right = false, bool mid = false, bool bold = false)
        {
            var go = new GameObject("text");
            go.transform.SetParent(_page.transform, false);
            var t = go.AddComponent<TMPro.TextMeshProUGUI>();
            t.text = s;
            t.fontSize = size;
            t.color = c;
            t.raycastTarget = false;
            t.richText = false;
            if (bold) t.fontStyle = TMPro.FontStyles.Bold;
            t.alignment = mid ? TMPro.TextAlignmentOptions.Center : right ? TMPro.TextAlignmentOptions.Right : TMPro.TextAlignmentOptions.Left;
            Put(t.rectTransform, x, y, w, h);
        }

        static void Button(string name, string label, float x, float y, float w, float h, bool can, Action act)
        {
            var r = Box(x, y, w, h, can ? Rust : Off);
            Say(label, x, y, w, h, 22, can ? Back : Dim, mid: true, bold: true);
            if (can) Buttons.Add((name, r, act));
        }

        static string Role(Man f) => f.Unit.Contains("commander") ? "Leader" : f.Unit.Contains("veteran") ? "Veteran" : "Ganger";

        static void Draw()
        {
            Buttons.Clear();
            if (_page != null)
            {
                _page.SetActive(false);
                UnityEngine.Object.Destroy(_page);
            }

            _page = new GameObject("page");
            _page.transform.SetParent(_root.transform, false);
            var all = _page.AddComponent<RectTransform>();
            all.anchorMin = all.anchorMax = all.pivot = new Vector2(0.5f, 0.5f);
            all.sizeDelta = new Vector2(1920, 1080);
            Box(-1000, -200, 3920, 1500, Back);

            var crew = _c.Crews[Me];
            var alive = crew.Fighters.Where(f => !f.Dead).ToList();
            var sel = alive.FirstOrDefault(f => f.Id == _pick) ?? alive[0];

            Box(60, 50, 10, 64, Rust);
            Say("YOUR CREW", 90, 44, 700, 76, 54, Text0, bold: true);
            Say($"{crew.Money} money     {crew.Turf} districts     fight {_c.Turn + 1}", 960, 50, 900, 64, 28, Text0, right: true);

            // who is in it
            Box(60, 150, 620, 850, Panel);
            var y = 166f;
            foreach (var f in alive)
            {
                var on = f == sel;
                var r = Box(76, y, 588, 66, on ? Lit : Row);
                if (on) Box(76, y, 6, 66, Rust);
                Say(f.Name, 100, y + 6, 330, 32, 25, Text0, bold: true);
                Say($"{Role(f)}, level {f.Level(_r)}", 100, y + 35, 330, 26, 18, Dim);
                var due = f.Points(_r) > 0 || f.Offer(_r).Count > 0;
                Say(f.Out > 0 ? $"out for {f.Out}" : due ? "level up" : "ready", 430, y, 216, 66, 21, f.Out > 0 ? Bad : due ? Rust : Good, right: true);
                var id = f.Id;
                Buttons.Add(("pick " + id, r, () =>
                {
                    _pick = id;
                    _said = "";
                    Draw();
                }));
                y += 74;
            }

            var cost = _r.HireCost;
            Button("hire", $"Hire a ganger  ({cost})", 76, 922, 588, 62, alive.Count < _r.CrewSize && crew.Money >= cost, () =>
            {
                Man n = null;
                Do(() => (n = _c.Hire(Me, _r)) != null, "");
                if (n == null) return;
                _pick = n.Id;
                _said = n.Name + " joins the crew";
                Draw();
            });

            // the one picked
            Box(710, 150, 560, 850, Panel);
            Box(734, 174, 96, 96, C(0x35, 0x5a, 0x8c));
            Say(string.Concat(sel.Name.Split(' ').Select(w => w[0])), 734, 174, 96, 96, 44, Text0, mid: true, bold: true);
            Say(sel.Name, 850, 170, 400, 56, 38, Text0, bold: true);
            Say($"{Role(sel)}, {sel.Kills} kills, {sel.Scars} scars", 850, 226, 400, 36, 22, Dim);

            var top = sel.Level(_r) >= _r.MaxLevel;
            Say(top ? $"Level {sel.Level(_r)}" : $"Level {sel.Level(_r)}, {sel.Xp % _r.XpPerLevel} of {_r.XpPerLevel} experience", 734, 292, 512, 32, 22, Text0);
            Box(734, 330, 512, 12, Off);
            Box(734, 330, 512f * (top ? 1f : sel.Xp % _r.XpPerLevel / (float)_r.XpPerLevel), 12, Rust);

            var points = sel.Points(_r);
            Say("STATS", 734, 372, 250, 36, 24, Dim, bold: true);
            Say(points == 1 ? "1 point to spend" : $"{points} points to spend", 946, 372, 300, 36, 22, points > 0 ? Rust : Dim, right: true);
            y = 418;
            foreach (var (id, name, what, now) in new[]
            {
                ("grit", "Grit", $"+{_r.GritHealth * 100:0} % health", sel.Grit), ("aim", "Aim", $"+{_r.AimDamage * 100:0} % damage", sel.Aim),
                ("pace", "Pace", $"+{_r.PaceSpeed * 100:0} % speed", sel.Pace), ("wits", "Wits", $"+{_r.WitsMoney} money a fight", sel.Wits)
            })
            {
                Box(734, y, 512, 76, Row);
                Say(name, 752, y + 6, 180, 36, 27, Text0, bold: true);
                Say(what, 752, y + 41, 220, 28, 18, Dim);
                for (var i = 0; i < _r.MaxStat; i++) Box(968 + i * 34, y + 25, 26, 26, i < now ? Rust : Off);
                Button("train " + id, "+", 1172, y + 12, 60, 52, points > 0 && now < _r.MaxStat, () => Do(() => sel.Train(id, _r), $"{sel.Name}: {name} up"));
                y += 86;
            }

            Say($"Health {sel.Health(_r):0}     Damage {sel.Damage(_r) * 100:0} %     Speed {sel.Speed(_r) * 100:0} %", 734, 774, 512, 40, 23, Text0);
            Button("treat", sel.Out > 0 ? $"Pay the medic, one fight less  ({_r.MedicCost})" : "Fit to fight", 734, 922, 512, 62, sel.Out > 0 && crew.Money >= _r.MedicCost,
                () => Do(() => Campaign.Treat(crew, sel, _r), $"{sel.Name} is patched up"));

            // perks
            Box(1300, 150, 560, 850, Panel);
            var offer = sel.Offer(_r);
            y = 172;
            if (offer.Count > 0)
            {
                Say("CHOOSE ONE PERK", 1324, y, 512, 36, 24, Rust, bold: true);
                y += 48;
                foreach (var p in offer)
                {
                    Box(1324, y, 512, 150, Row);
                    Box(1324, y, 6, 150, Rust);
                    Say(p.Name, 1350, y + 10, 470, 38, 28, Text0, bold: true);
                    Say(p.Text, 1350, y + 48, 470, 32, 20, Dim);
                    Button("perk " + p.Id, "Take it", 1350, y + 92, 160, 44, true, () => Do(() => sel.Learn(p.Id, _r), $"{sel.Name} learns {p.Name}"));
                    y += 164;
                }

                y += 16;
            }

            Say("PERKS", 1324, y, 512, 36, 24, Dim, bold: true);
            y += 46;
            foreach (var p in sel.Has(_r))
            {
                Box(1324, y, 512, 74, Row);
                Say(p.Name, 1342, y + 6, 480, 34, 25, Text0, bold: true);
                Say(p.Text, 1342, y + 39, 480, 28, 18, Dim);
                y += 84;
            }

            if (sel.Perks.Count == 0) Say($"None yet. One at every {_r.PerkEvery} levels.", 1324, y, 512, 34, 21, Dim);

            Say(_said, 60, 1012, 1200, 44, 24, Good);
            Say(_key + " closes", 1460, 1012, 400, 44, 22, Dim, right: true);
        }
    }

    /// <summary>With a file "screentest" beside the DLL: opens the screen in the menu, presses the buttons it lists, takes pictures, quits.</summary>
    internal static class ScreenTest
    {
        static string[] _do;
        static int _i = -1;
        static float _at;

        internal static void Tick()
        {
            if (_i == -1)
            {
                var f = Path.Combine(Plugin.Home, "screentest");
                _do = File.Exists(f) ? File.ReadAllLines(f).Where(l => l.Length > 0).ToArray() : Array.Empty<string>();
                _i = _do.Length == 0 ? -2 : 0;
            }

            if (_i < 0 || Time.realtimeSinceStartup < _at) return;
            if (_i == 0 && _at == 0f)
            {
                try
                {
                    if (!CrewScreen.InMenu()) return;
                }
                catch
                {
                    return; // the services come up one by one
                }

                _at = Time.realtimeSinceStartup + 6f; // let the title screen finish
                return;
            }

            _at = Time.realtimeSinceStartup + 1.5f;
            if (_i >= _do.Length)
            {
                _i = -2;
                Plugin.Note("screentest: done");
                Application.Quit();
                return;
            }

            var l = _do[_i++];
            if (l == "open") CrewScreen.Open();
            else if (!CrewScreen.Shown) Plugin.Note($"screentest: {l}: THE SCREEN IS NOT OPEN");
            else if (l.StartsWith("shot ")) ScreenCapture.CaptureScreenshot(Path.Combine(Plugin.Home, l.Substring(5) + ".png"));
            else Plugin.Note($"screentest: {l}: {(CrewScreen.Press(l) ? "pressed" : "NO SUCH BUTTON")}");
        }
    }
}
