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
    /// Pause and give orders. The game's own pause refuses every order while it lasts (seen: selections answered with -1, an
    /// empty command queue), so time is stopped here without telling the game: orders wait in its queue until time runs again.
    /// Only in gang fights.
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
        static bool _on;
        static float _was = 1f;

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
            if (_on) Set(false, "another battle");
            Game = game;
            _begun = _failed = _fell = false;
            PauseTest.Reset();
            Show(false);
        }

        internal static void Fell() => _fell = true;

        internal static void Set(bool on, string why)
        {
            if (on == _on) return;
            _on = on;
            if (on)
            {
                if (Time.timeScale > 0f) _was = Time.timeScale;
                Time.timeScale = 0f;
            }
            else if (!Time0.IsPaused) Time.timeScale = _was; // else the game's menu is open and starts time itself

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
                    if (!Time0.IsPaused) Set(!_on, "key"); // not over the menu or a film
                }

                if (_on && Time.timeScale != 0f && !Time0.IsPaused) Time.timeScale = 0f; // closing the menu starts time again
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

        static int _asked;
        static Row _control;
        static int _try, _look;

        /// <summary>One line about what a fighter is doing right now, from the battle's own books.</summary>
        static string Doing(int id, Vector2 at)
        {
            var b = KingArt.BattleLib.Battle.BehaviourSystem;
            var o = KingArt.BattleLib.Battle.OrderSystem;
            var to = b.TryGetMoveTarget(id, out var m) ? $"{m.X:0.0},{m.Y:0.0}" : "none";
            return $"at {at.x:0.0},{at.y:0.0}, order {b.GetActiveOrder(id)}, given order {o.HasActiveOrder(id)}, queued {o.HasQueuedOrder(id)}, move target {to}, free for orders {b.CanGetNewOrder(id)}";
        }

        /// <summary>Select one fighter the way a click does, by command; the number says later whether the battle took it.</summary>
        static void Take(int id) =>
            _asked = Pause.Game.Select(KingArt.BattleLib.Control.Commands.SelectMode.Replace, id, Pause.Game.LocalPlayerBattleSlotId);

        /// <summary>Test only: how far an order got. Read from the battle's own books, no hooks into its commands.</summary>
        static string State(SelectionManager pick, int id)
        {
            var g = Pause.Game;
            var h = g.CommandHandler;
            var l = h?.TryCast<KingArt.GameLib.Control.LocalCommandHandler>();
            var order = pick.UnitService.TryGetCurrentOrder(id, out var o) ? o.ToString() : "unknown";
            var me = "no such operator";
            var ps = KingArt.BattleLib.Battle.BattleParticipantSystem;
            if (h != null && ps != null && ps.TryGetOperatorForSelection(h.LocalOperatorId, out var op) && op != null)
                me = $"last request taken {op.Selection.LastProcessedRequestId}, has selected {op.Selection.MainSelection}, may select this one: {KingArt.BattleLib.Players.OperatorSelection.IsSelectable(id)}";
            return $"unit {id}, order {order}; asked {_asked}, {me}; waiting {(l == null ? "?" : l._commandBuffer._commands.Count.ToString())}; "
                + $"player {g.LocalPlayerId}, operator {h?.LocalOperatorId}, slot {(int)g.LocalPlayerBattleSlotId}, unit's slot {(int)pick.EntityService.GetBattleSlotId(id)}, tick {h?.Tick}";
        }

        internal static void Reset()
        {
            _asked = 0;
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
                    var first = Pause.Crew();
                    if (first.Count == 0) return;
                    _step = 11; // the fight's script gives its own order at the start: let that pass
                    _at = now + 5f;
                    return;
                case 11:
                    var one = Pause.Crew();
                    if (one.Count == 0) return;
                    _control = new Row { Id = one[one.Count - 1].id, Who = one[one.Count - 1].who, From = Where(one[one.Count - 1].id) };
                    _try = 0;
                    _step = 12;
                    return;
                case 12: // three ways to send the same fighter back, each watched for two seconds
                    if (_try == 3 || _control.Who.Fell)
                    {
                        _step = 2;
                        return;
                    }

                    _control.From = Where(_control.Id);
                    _control.To = _control.From + new Vector2(-14, 0);
                    Plugin.Note($"pausetest: try {_try} before: {Doing(_control.Id, _control.From)}");
                    Take(_control.Id);
                    var goal = new Vector2D(_control.To.x, _control.To.y);
                    if (_try == 0) Pause.Game.Move(goal, Vector2D.Zero, -1, false);
                    else if (_try == 1) Pause.Game.Move(goal, new Vector2D(-1f, 0f), -1, false);
                    else Pause.Game.AttackMove(goal, false);
                    _look = 0;
                    _step = 13;
                    _at = now + 0.1f;
                    return;
                case 13:
                    Plugin.Note($"pausetest: try {_try} look {_look}: {Doing(_control.Id, Where(_control.Id))}");
                    _at = now + 0.25f;
                    if (++_look < 8) return;
                    _try++;
                    _step = 12;
                    return;
                case 2:
                    Plugin.Note($"pausetest: control, no pause: {_control.Who.Name} had 14 m to go, {(_control.To - Where(_control.Id)).magnitude:0.0} m left{(_control.Who.Fell ? ", fell" : "")}; {State(pick, _control.Id)}");
                    Pause.Set(true, "test");
                    var i = 0;
                    foreach (var (id, who) in Pause.Crew())
                    {
                        var r = new Row { Id = id, Who = who, From = Where(id), To = Where(id) + new Vector2(-14, (i++ % 2 == 0 ? 6 : -6)) };
                        Rows.Add(r);
                        Take(id);
                        Pause.Game.Move(new Vector2D(r.To.x, r.To.y), Vector2D.Zero, -1, false);
                    }

                    Plugin.Note($"pausetest: {Rows.Count} orders given in one pause; {(Rows.Count > 0 ? State(pick, Rows[0].Id) : "")}");
                    _step = 3;
                    _at = now + 6f;
                    return;
                case 3:
                    foreach (var r in Rows) r.Held = Where(r.Id);
                    if (Rows.Count > 0) Plugin.Note("pausetest: end of the pause: " + State(pick, Rows[0].Id));
                    Pause.Set(false, "test");
                    _step = 4;
                    _at = now + 5f;
                    return;
                default:
                    int still = 0, went = 0, alive = 0;
                    foreach (var r in Rows)
                        if (!r.Who.Fell)
                        {
                            Plugin.Note("pausetest: after: " + State(pick, r.Id));
                            break;
                        }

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
