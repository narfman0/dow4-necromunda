using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using KingArt.GameCore;
using KingArt.Selection;
using KingArt.TimeScale;
using UnityEngine;
using UnityEngine.InputSystem;
using Vectrics;

namespace DoW4Gang
{
    /// <summary>
    /// Pause and give orders. Uses the game's own single-player pause, which stops time without opening a menu; orders wait
    /// in the game's command queue until time runs again. Only in gang fights.
    /// </summary>
    internal static class Pause
    {
        internal static KingArt.GameLib.Game Game;
        static ConfigEntry<bool> _atStart, _onFall;
        static Key _key = Key.F6;
        static GameObject _label;
        static volatile bool _fell; // removals are reported from the simulation's thread
        static bool _begun, _failed;
        static float _next;

        static ITimeScaleManager Time0 => ServiceLocator.GetService<ITimeScaleManager>();
        static bool Mine(ITimeScaleManager t) => (t.CurrentCauses & PauseCause.PauseFeature) == PauseCause.PauseFeature;

        internal static void Bind(ConfigFile c)
        {
            var key = c.Bind("Pause", "Key", "F6", "Pauses and resumes a gang fight. A Unity Input System key name: F6, Space, CapsLock, Backquote ... The game still acts on its own keys.");
            _atStart = c.Bind("Pause", "AtStart", true, "Pause when a fight begins.");
            _onFall = c.Bind("Pause", "WhenOneFalls", true, "Pause when one of your fighters goes down.");
            if (!Enum.TryParse(key.Value, true, out _key))
            {
                _key = Key.F6;
                Plugin.Note($"pause: no key called '{key.Value}', using F6");
            }
        }

        static bool Unattended => File.Exists(Path.Combine(Plugin.Home, "unattended"));

        internal static void Reset(KingArt.GameLib.Game game)
        {
            Game = game;
            _begun = _failed = _fell = false;
            PauseTest.Reset();
            Show(false);
        }

        internal static void Fell() => _fell = true;

        internal static void Set(bool on, string why)
        {
            var t = Time0;
            if (on == Mine(t)) return;
            if (on) t.Pause(PauseCause.PauseFeature);
            else t.Resume(PauseCause.PauseFeature);
            Show(on);
            Plugin.Note($"pause: {(on ? "on" : "off")} ({why})");
        }

        public static void Tick()
        {
            if (!Fight.On || _failed) return;
            try
            {
                var k = Keyboard.current;
                if (k != null && k[_key].wasPressedThisFrame)
                {
                    var t = Time0;
                    if (Mine(t)) Set(false, "key");
                    else if (!t.IsPaused) Set(true, "key"); // not over the menu or a film
                }

                PauseTest.Tick();
                if (_fell)
                {
                    _fell = false;
                    if (_onFall.Value && !Unattended) Set(true, "one of yours fell");
                }

                if (_begun || Time.realtimeSinceStartup < _next) return;
                _next = Time.realtimeSinceStartup + 0.25f;
                if (Crew().Count == 0) return;
                _begun = true;
                if (_atStart.Value && !Unattended) Set(true, "the fight begins");
            }
            catch (Exception e)
            {
                _failed = true;
                Plugin.L.LogError("gang: pause switched off: " + e);
            }
        }

        internal static void Over()
        {
            try
            {
                Set(false, "the fight is over");
            }
            catch (Exception e)
            {
                Plugin.Note("pause: " + e.Message);
            }
        }

        /// <summary>Unit ids of the player's fighters.</summary>
        internal static List<(int id, Fighter who)> Crew()
        {
            var o = new List<(int, Fighter)>();
            var s = ServiceLocator.GetService<ISelectionManager>()?.TryCast<SelectionManager>();
            if (s == null) return o;
            try
            {
                var e = s.EntityService;
                foreach (var x in Fight.All.Values)
                {
                    if (x.Crew != "crew" || x.Fell) continue;
                    var l = e.GetEntitiesOfIdentifier("unit_" + x.Id);
                    if (l != null && l.Count > 0) o.Add((l[0], x));
                }
            }
            catch (Exception ex) when (!_begun && ex.Message.Contains("not ready"))
            {
                o.Clear(); // the battle is still being set up: asked again a little later
            }

            return o;
        }

        static void Show(bool on)
        {
            if (_label == null)
            {
                if (!on) return;
                _label = new GameObject("gang_pause") { hideFlags = HideFlags.DontUnloadUnusedAsset };
                UnityEngine.Object.DontDestroyOnLoad(_label);
                var c = _label.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 30000;
                var scale = _label.AddComponent<UnityEngine.UI.CanvasScaler>();
                scale.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scale.referenceResolution = new Vector2(1920, 1080);
                var go = new GameObject("text");
                go.transform.SetParent(_label.transform, false);
                var t = go.AddComponent<TMPro.TextMeshProUGUI>();
                t.text = "PAUSED  -  give orders, " + _key + " to go on";
                t.fontSize = 34;
                t.alignment = TMPro.TextAlignmentOptions.Center;
                t.color = new Color(1f, 0.82f, 0.35f);
                t.raycastTarget = false; // clicks go to the battle below
                var r = t.rectTransform;
                r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.86f);
                r.sizeDelta = new Vector2(900, 60);
            }

            _label.SetActive(on);
        }
    }

    /// <summary>With a file "pausetest" beside the DLL: one pause, a different move order for every fighter, then who went where.</summary>
    internal static class PauseTest
    {
        sealed class Row
        {
            internal int Id;
            internal Fighter Who;
            internal Vector2 From, To, Held;
        }

        static readonly List<Row> Rows = new List<Row>();
        static int _step;
        static float _at;

        internal static void Reset()
        {
            Rows.Clear();
            _step = File.Exists(Path.Combine(Plugin.Home, "pausetest")) ? 1 : 0;
            _at = 0;
        }

        internal static void Tick()
        {
            if (_step == 0) return;
            var now = Time.realtimeSinceStartup;
            if (_at > now) return;
            var pick = ServiceLocator.GetService<ISelectionManager>().TryCast<SelectionManager>();
            if (pick == null) return;
            Vector2 Where(int id) => pick.SpatialService.TryGetPosition2D(id, out var v) ? new Vector2(v.x, -v.y) : new Vector2(float.NaN, float.NaN);
            switch (_step)
            {
                case 1:
                    if (Pause.Crew().Count == 0) return;
                    _step = 2;
                    _at = now + 1.5f;
                    return;
                case 2:
                    Pause.Set(true, "test");
                    var i = 0;
                    foreach (var (id, who) in Pause.Crew())
                    {
                        var r = new Row { Id = id, Who = who, From = Where(id), To = new Vector2(-172, -118 + 8 * i++) };
                        Rows.Add(r);
                        Pause.Game.Select(KingArt.BattleLib.Control.Commands.SelectMode.Replace, id, Pause.Game.LocalPlayerBattleSlotId);
                        Pause.Game.Move(new Vector2D(r.To.x, r.To.y), Vector2D.Zero, -1, false);
                    }

                    Plugin.Note($"pausetest: {Rows.Count} orders given in one pause");
                    _step = 3;
                    _at = now + 6f;
                    return;
                case 3:
                    foreach (var r in Rows) r.Held = Where(r.Id);
                    Pause.Set(false, "test");
                    _step = 4;
                    _at = now + 9f;
                    return;
                default:
                    int still = 0, went = 0, alive = 0;
                    foreach (var r in Rows)
                    {
                        var p = Where(r.Id);
                        float slip = (r.Held - r.From).magnitude, way = (r.To - r.From).magnitude, left = (r.To - p).magnitude;
                        if (slip < 0.05f) still++;
                        var ok = left < Math.Max(3f, way * 0.5f);
                        if (!r.Who.Fell) alive++;
                        if (!r.Who.Fell && ok) went++;
                        Plugin.Note($"pausetest: {r.Who.Name}: moved {slip:0.00} m while paused; {way:0} m to go, {left:0.0} m left{(r.Who.Fell ? ", fell" : ok ? "" : ", DID NOT OBEY")}");
                    }

                    Plugin.Note($"pausetest: {still} of {Rows.Count} stood still while paused; {went} of {alive} standing went to their own place");
                    _step = 0;
                    return;
            }
        }
    }
}
