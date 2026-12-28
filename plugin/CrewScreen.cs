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
        static string _pick, _said = "", _mode = "crew", _tab = "perks";
        static List<GangType> _gangs;
        static List<string> _news = new List<string>();
        static Key _key = Key.F7;
        static bool _failed;

        static Color C(int r, int g, int b) => new Color(r / 255f, g / 255f, b / 255f);
        const string Scenario = "HiveCity_Manufactorum_Gang_roster";
        /// <summary>With the game's own saves, so that removing the mod does not remove the campaign. Tests keep theirs beside the DLL.</summary>
        static string Folder => File.Exists(Path.Combine(Plugin.Home, "unattended")) ? Plugin.Home : Path.Combine(Application.persistentDataPath, "DoW4Gang");
        static string Save => Path.Combine(Folder, "campaign.json");
        static string Result => Path.Combine(Plugin.Home, "result.json");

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

                if (_leave && !InMenu()) _leave = false;
                if (_fought && !_leave && InMenu())
                {
                    _fought = false; // back from the fight: straight to what it cost
                    Open();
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

        static bool _fought, _leave;

        static void Go(string foe)
        {
            var roster = Files.Prepare(_c, foe, _r);
            File.WriteAllText(Path.Combine(Plugin.Home, "roster.json"), roster);
            Files.Save(_c, Save);
            Close();
            _fought = true;
            _leave = true;
            var args = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppSystem.Object>(new Il2CppSystem.Object[] { (Il2CppSystem.String)Scenario });
            ServiceLocator.GetService<KingArt.DebugCommands.Services.IDebugCommandsService>().ExecuteCommand("Start_Scenario", args);
            Plugin.Note($"fight started against {_c.Crews[foe].Name}");
        }

        /// <summary>Takes a finished fight into the campaign, once.</summary>
        static void Settle()
        {
            if (_c.Opponent == null || !File.Exists(Result)) return;
            try
            {
                _news = Files.Apply(Save, Result, _gangs, _r);
                _c = Files.Load(Save, _gangs);
                _mode = "after";
                Plugin.Note($"fight taken over, {_news.Count} lines of news");
            }
            catch (InvalidDataException e)
            {
                _said = "";
                Plugin.Note("result not used: " + e.Message);
            }

            File.Delete(Result);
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
            _gangs = Files.Gangs(Path.Combine(Plugin.Home, "gangs.json"));
            Directory.CreateDirectory(Folder);
            _c = File.Exists(Save) ? Files.Load(Save, _gangs) : null;
            _mode = _c == null ? "gangs" : "crew";
            if (_c != null)
            {
                Settle();
                _pick = _c.Crews[Me].Fighters.FirstOrDefault(f => !f.Dead)?.Id;
            }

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

        static string Role(Man f)
        {
            var t = _c.TypeOf(_c.Crews[Me]);
            if (t == null || f.Role == "ganger") return f.Role == "leader" ? "Leader" : "Ganger";
            return f.Role == "leader" ? t.Leader : t.Champions[f.Id[f.Id.Length - 1] % t.Champions.Count];
        }

        static Color Of(double[] c) => new Color((float)c[0], (float)c[1], (float)c[2]);

        static void Turn(string mode)
        {
            _mode = mode;
            _said = "";
            Draw();
        }

        static void Head(string title, string right)
        {
            Box(60, 50, 10, 64, Rust);
            Say(title, 90, 44, 900, 76, 54, Text0, bold: true);
            Say(right, 960, 50, 900, 64, 28, Text0, right: true);
        }

        static void DrawGangs()
        {
            Head("CHOOSE YOUR GANG", "the other three become your rivals");
            var x = 60f;
            foreach (var g in _gangs.Take(4))
            {
                Box(x, 170, 435, 780, Panel);
                Box(x, 170, 435, 90, Of(g.Plate));
                Box(x, 260, 435, 22, Of(g.Cloth));
                Say(g.Name, x + 24, 300, 390, 50, 34, Text0, bold: true);
                Say(g.Style, x + 24, 350, 390, 34, 23, Rust);
                Say(g.About, x + 24, 396, 390, 110, 22, Dim);
                var y = 530f;
                foreach (var (what, v) in new[] { ("Health", g.Health), ("Damage", g.Damage), ("Speed", g.Speed) })
                {
                    Say(what, x + 24, y, 140, 34, 22, Text0);
                    Box(x + 160, y + 10, 180, 14, Off);
                    Box(x + 160, y + 10, 180f * (float)Math.Min(1, Math.Max(0.05, (v - 0.7) / 0.6)), 14, Rust);
                    Say($"{v * 100:0}", x + 350, y, 61, 34, 22, Text0, right: true);
                    y += 44;
                }

                Say("Cheaper gear: " + string.Join(", ", g.Likes.Select(l => _r.Gear.First(k => k.Id == l).Name)), x + 24, y + 16, 390, 70, 21, Dim);
                var id = g.Id;
                Button("found " + id, "Lead them", x + 24, 866, 387, 62, true, () =>
                {
                    _c = Files.Found(_gangs, id, Environment.TickCount & 0xffff, _r);
                    Files.Save(_c, Save);
                    _pick = _c.Crews[Me].Fighters[0].Id;
                    Turn("crew");
                });
                x += 455;
            }
        }

        static void DrawFoes()
        {
            var ready = _c.Pick(Me, _r).Count;
            Head("PICK A FIGHT", $"{ready} of yours are fit");
            var x = 60f;
            foreach (var (key, crew) in _c.Crews.Where(k => k.Key != Me))
            {
                var t = _c.TypeOf(crew);
                var fit = _c.Pick(key, _r);
                Box(x, 170, 586, 640, Panel);
                Box(x, 170, 586, 70, Of(t.Plate));
                Box(x, 240, 586, 18, Of(t.Cloth));
                Say(crew.Name, x + 28, 280, 530, 50, 36, Text0, bold: true);
                Say(t.Style, x + 28, 332, 530, 34, 24, Rust);
                Say($"{fit.Count} fit to fight, average level {(fit.Count == 0 ? 0 : fit.Average(f => (double)f.Level(_r))):0.0}", x + 28, 400, 530, 36, 24, Text0);
                Say($"{crew.Turf} districts", x + 28, 440, 530, 36, 24, Text0);
                Say(crew.Turf > 0 ? "Win and one of them is yours." : "Nothing left to take, but it still pays.", x + 28, 490, 530, 36, 21, Dim);
                Button("fight " + key, "Fight", x + 28, 720, 530, 62, ready > 0 && fit.Count > 0, () => Go(key));
                x += 607;
            }

            Button("back", "Back to the crew", 60, 850, 400, 62, true, () => Turn("crew"));
        }

        static void DrawAfter()
        {
            Head("AFTER THE FIGHT", $"{_c.Crews[Me].Money} money     {_c.Crews[Me].Turf} districts");
            Box(60, 150, 1800, 770, Panel);
            var mine = _c.Crews[Me].Name;
            var i = 0;
            foreach (var l in _news.OrderByDescending(l => l.StartsWith(mine, StringComparison.Ordinal)).Take(36))
            {
                Say(l, 90 + 890 * (i / 18), 170 + 41 * (i % 18), 870, 38, 22, l.StartsWith(mine, StringComparison.Ordinal) ? Text0 : Dim);
                i++;
            }

            if (_news.Count == 0) Say("Nobody was hurt and nothing changed hands.", 90, 170, 1600, 40, 24, Text0);
            Button("on", "To the crew", 1460, 940, 400, 62, true, () => Turn("crew"));
        }

        static void DrawGear(Crew crew, Man sel)
        {
            var t = _c.TypeOf(crew);
            var y = 236f;
            foreach (var g in _r.Gear)
            {
                var on = sel.Loadout.TryGetValue(g.Slot, out var has) && has == g.Id;
                var spare = crew.Stash.Count(x => x == g.Id);
                var price = crew.Price(g, t, _r);
                Box(1324, y, 512, 68, on ? Lit : Row);
                Say(g.Name + (spare > 0 ? $"  ({spare} spare)" : ""), 1342, y + 4, 330, 34, 23, Text0, bold: true);
                Say(g.Text, 1342, y + 36, 340, 28, 17, Dim);
                var free = spare > 0 || g.Cost == 0;
                if (on) Button("off " + g.Id, "Take off", 1690, y + 10, 132, 48, g.Cost > 0, () => Do(() => crew.Strip(sel, g.Slot), $"{g.Name} back in the stash"));
                else
                    Button("gear " + g.Id, free ? "Equip" : $"Buy {price}", 1690, y + 10, 132, 48, sel.CanCarry(g) && (free || crew.Money >= price),
                        () => Do(() => (free || crew.Buy(g, t, _r)) && crew.Equip(sel, g), $"{sel.Name} takes the {g.Name.ToLowerInvariant()}"));
                y += 74;
            }
        }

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

            if (_mode == "gangs") { DrawGangs(); return; }
            if (_mode == "fight") { DrawFoes(); return; }
            if (_mode == "after") { DrawAfter(); return; }
            var crew = _c.Crews[Me];
            var alive = crew.Fighters.Where(f => !f.Dead).ToList();
            if (alive.Count == 0)
            {
                Head("NOBODY IS LEFT", $"{_c.Turn} fights");
                Say($"{crew.Name} is gone. Their districts have new owners.", 90, 160, 1500, 50, 28, Dim);
                Button("again", "Start again with a new gang", 90, 240, 520, 62, true, () =>
                {
                    File.Move(Save, Save + ".ended", true);
                    _c = null;
                    Turn("gangs");
                });
                return;
            }

            var sel = alive.FirstOrDefault(f => f.Id == _pick) ?? alive[0];

            Box(60, 50, 10, 64, Rust);
            Say((crew.Name ?? "Your crew").ToUpperInvariant(), 90, 44, 900, 76, 54, Text0, bold: true);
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
            Box(734, 174, 96, 96, _c.TypeOf(crew) == null ? C(0x35, 0x5a, 0x8c) : Of(_c.TypeOf(crew).Cloth));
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
            foreach (var (id, name, at) in new[] { ("perks", "Perks", 1324f), ("gear", "Gear", 1584f) })
            {
                var r = Box(at, 168, 252, 52, _tab == id ? Lit : Row);
                Say(name, at, 168, 252, 52, 23, _tab == id ? Text0 : Dim, mid: true, bold: true);
                Buttons.Add(("tab " + id, r, () =>
                {
                    _tab = id;
                    Draw();
                }));
            }

            Button("go", "Pick a fight", 1160, 1012, 280, 50, _c.Pick(Me, _r).Count > 0, () => Turn("fight"));
            Say(_said, 60, 1012, 1080, 44, 24, Good);
            Say(_key + " closes", 1460, 1012, 400, 44, 22, Dim, right: true);
            if (_tab == "gear")
            {
                DrawGear(crew, sel);
                return;
            }

            y = 244;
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
        }
    }

    /// <summary>With a file "screentest" beside the DLL: opens the screen in the menu, presses the buttons it lists, takes pictures, quits.</summary>
    internal static class ScreenTest
    {
        static string[] _do;
        static int _i = -1;
        static float _at, _since, _leaveAt;
        static KingArt.UI.ViewModels.MatchResultViewModel _results;

        /// <summary>The result screen opened: leave it by its own menu button once it has settled.</summary>
        public static void Results(KingArt.UI.ViewModels.MatchResultViewModel __instance)
        {
            _results = __instance;
            _leaveAt = Time.realtimeSinceStartup + 12f;
        }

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
            if (_i < _do.Length && _do[_i] == "wait")
            {
                if (_since == 0f) _since = Time.realtimeSinceStartup;
                if (!CrewScreen.Shown && Time.realtimeSinceStartup - _since < 500f)
                {
                    if (_results != null && Time.realtimeSinceStartup > _leaveAt)
                    {
                        var r = _results;
                        _results = null;
                        Plugin.Note("screentest: result screen: to the menu");
                        r._returnToMenuButton.OnClick();
                    }

                    return;
                }

                Plugin.Note($"screentest: wait: {(CrewScreen.Shown ? "the crew screen is back" : "THE CREW SCREEN DID NOT COME BACK")} after {Time.realtimeSinceStartup - _since:0} s");
                _since = 0f;
                _i++;
                return;
            }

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
