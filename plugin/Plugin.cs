using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using KingArt.BattleLib.Data.Overrides;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Messages.Public;
using KingArt.Data;
using KingArt.ListWrapper;
using U = UnityEngine.Object;

namespace DoW4Gang
{
    /// <summary>
    /// One unit per fighter. roster.json beside the DLL lists the crews; before a gang fight is set up every fighter gets a
    /// copy of a shipped unit with its own id, name and health, and after it result.json says who fell and who won.
    /// Only scenarios with "_Gang_" in their id are touched. Nothing is written to the game's files.
    /// </summary>
    [BepInPlugin("narfman0.dow4.gang", "DoW4 Gang", "0.1.0")]
    public sealed class Plugin : BasePlugin
    {
        internal static ManualLogSource L;
        internal static string Home;

        public override void Load()
        {
            L = Log;
            Home = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
            Pause.Bind(Config);
            CrewScreen.Bind(Config);
            var h = new Harmony("narfman0.dow4.gang");
            void Hook(Type t, string method, Type by, string pre = null, string post = null)
            {
                try
                {
                    h.Patch(AccessTools.Method(t, method), pre == null ? null : new HarmonyMethod(by, pre), post == null ? null : new HarmonyMethod(by, post));
                }
                catch (Exception e)
                {
                    Note($"could not hook {t.Name}.{method}: {e.Message}");
                }
            }

            Hook(typeof(KingArt.GameLib.Game), "SetupBattle", typeof(Fight), pre: nameof(Fight.Setup));
            Hook(typeof(KingArt.BattleLib.Statistic.StatisticSystem), "OnEntityRemoved", typeof(Fight), post: nameof(Fight.Removed));
            Hook(typeof(Assets.Code.Gameplay.GameResultService), "NavigateToResult", typeof(Fight), pre: nameof(Fight.Finished)); // a hook on HandleGameFinished never fired
            Hook(typeof(KingArt.Localization.Internal.Text.LocalizationTextManager), "LocalizeString", typeof(Fight), post: nameof(Fight.Text));
            Hook(typeof(KingArt.Localization.Internal.Text.LocalizationTextManager), "HasKey", typeof(Fight), post: nameof(Fight.HasText));
            Hook(typeof(KingArt.Dow.Pool.ModelInstance), "OnRetrieveInstance", typeof(Colours), post: nameof(Colours.Ready));
            try
            {
                h.Patch(AccessTools.Method(typeof(KingArt.Dow.Pool.ModelInstance), "RefreshID",
                    new[] { typeof(int), typeof(KingArt.BattleLib.Factions.FactionSchemeID), typeof(string) }),
                    postfix: new HarmonyMethod(typeof(Colours), nameof(Colours.Ready)));
            }
            catch (Exception e)
            {
                Note("could not hook ModelInstance.RefreshID: " + e.Message);
            }

            var tick = Type.GetType("KingArt.GameCore.Internal.ApplicationUpdater.ApplicationUpdateBehaviour, KingArt.GameCore.Internal", false);
            if (tick != null) Hook(tick, "Update", typeof(Colours), post: nameof(Colours.Tick));
            if (tick != null) Hook(tick, "Update", typeof(Pause), post: nameof(Pause.Tick));
            if (tick != null) Hook(tick, "Update", typeof(CrewScreen), post: nameof(CrewScreen.Tick));
            else Note("no tick: crews keep the stock colours");
            if (File.Exists(Path.Combine(Home, "pausetest")))
            {
                Hook(typeof(KingArt.BattleLib.Control.SelectCommandExecutor), "Execute", typeof(PauseTest), post: nameof(PauseTest.SawSelect));
                Hook(typeof(KingArt.BattleLib.Control.MoveCommandExecutor), "Execute", typeof(PauseTest), post: nameof(PauseTest.SawMove));
            }

            Note("armed");
        }

        internal static void Note(string line) => L.LogInfo("gang: " + line);
    }

    internal sealed class Fighter
    {
        internal string Id, Name, Donor, Crew;
        internal float Health, Damage = 1, Speed = 1;
        internal bool Fell;
        internal int By;
    }

    internal static class Fight
    {
        static readonly Regex Ours = new Regex("gang_[a-z]+_[0-9]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        internal static readonly Dictionary<string, Fighter> All = new Dictionary<string, Fighter>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Odd = new HashSet<string>();
        internal static bool On;
        static string _scenario;

        /// <summary>The fighter key inside any id made here (unit_gang_crew_01, md_gang_crew_01_1), else null.</summary>
        internal static string Key(string id)
        {
            if (id == null) return null;
            var m = Ours.Match(id);
            return m.Success ? m.Value.ToLowerInvariant() : null;
        }

        public static void Setup(KingArt.GameLib.Game __instance, KingArt.BattleLib.Config.ScenarioConfig __1, bool __5)
        {
            On = false;
            Pause.Reset(__instance);
            try
            {
                _scenario = __1?.Identifier;
                if (__5 || _scenario == null || !_scenario.Contains("_Gang_")) return;
                Colours.Clear();
                All.Clear();
                Odd.Clear();
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Plugin.Home, "roster.json")));
                foreach (var crew in doc.RootElement.GetProperty("crews").EnumerateObject())
                {
                    Colours.Set(crew.Name, crew.Value.GetProperty("plate"), crew.Value.GetProperty("cloth"));
                    foreach (var f in crew.Value.GetProperty("fighters").EnumerateArray())
                    {
                        var x = new Fighter
                        {
                            Id = f.GetProperty("id").GetString(), Name = f.GetProperty("name").GetString(), Crew = crew.Name,
                            Donor = f.GetProperty("unit").GetString(), Health = f.GetProperty("health").GetSingle()
                        };
                        if (f.TryGetProperty("damage", out var dmg)) x.Damage = dmg.GetSingle();
                        if (f.TryGetProperty("speed", out var spd)) x.Speed = spd.GetSingle();
                        Make(x);
                        All[x.Id] = x;
                    }
                }

                On = true;
                Plugin.Note($"{All.Count} fighters ready for {_scenario}");
            }
            catch (Exception e)
            {
                Plugin.L.LogError("gang: the crews could not be made: " + e);
            }
        }

        static void Make(Fighter x)
        {
            var id = "unit_" + x.Id;
            if (!UnitData.TryGetData(x.Donor, out var src)) throw new Exception("no unit " + x.Donor);
            var u = U.Instantiate(src);
            if (u.SimulationData.Pointer == src.SimulationData.Pointer) throw new Exception("shallow unit copy");
            u.name = u._identifier = id;
            u.SpawnlordTags?.Clear();
            var log = new List<string>();
            for (var i = 0; i < u.Models.Count; i++)
            {
                var m = U.Instantiate(u.Models[i].Model);
                m.name = m._identifier = "md_" + x.Id + (i == 0 ? "" : "_" + i);
                var s = m.SimulationData;
                var hp = s._maxHealth;
                log.Add($"{u.Models[i].Model._identifier} x{u.Models[i].Amount} " + Scale(s._skirmishOverrides, ref hp, x.Health));
                s._maxHealth = hp;
                if (x.Speed != 1f)
                {
                    s.RunSpeed *= x.Speed;
                    s.CombatSpeed *= x.Speed;
                    s.ChargeSpeed *= x.Speed;
                    log.Add($"speed x{x.Speed:0.00}");
                }

                Arm(x, m.UnitySystemData, log);
                m.Register();
                u.Models[i].Model = m;
            }

            for (var i = 0; i < u.Vehicles.Count; i++)
            {
                var v = U.Instantiate(u.Vehicles[i].Vehicle);
                v.name = v._identifier = "md_" + x.Id + "_v" + (i == 0 ? "" : "_" + i);
                var s = v.SimulationData;
                var hp = s._maxHealth;
                log.Add($"{u.Vehicles[i].Vehicle._identifier} x{u.Vehicles[i].Amount} " + Scale(s._skirmishOverrides, ref hp, x.Health));
                s._maxHealth = hp;
                v.Register();
                u.Vehicles[i].Vehicle = v;
            }

            Arm(x, u.UnitySystemData, log);
            u.Register();
            Plugin.Note($"{x.Id} \"{x.Name}\" from {x.Donor}: {string.Join("; ", log)}; known to the game: {UnitData.TryGetData(id, out _)}");
        }

        static int _weapon;

        /// <summary>Own copies of the weapons, so that one fighter's aim does not change everybody's gun.</summary>
        static void Arm(Fighter x, SystemDataList list, List<string> log)
        {
            if (x.Damage == 1f || list == null || list._list == null) return;
            foreach (var item in list._list)
            {
                var w = item?.TryCast<WeaponData>();
                var from = w?.WeaponSharedData;
                if (from == null) continue;
                if (from.SharedAimBoneWeaponSharedData != null || from.AttachedCombiWeaponSharedData != null)
                {
                    log.Add(from._identifier + " belongs to a pair: left as it is");
                    continue;
                }

                var g = U.Instantiate(from);
                g.name = g._identifier = $"wpn_{x.Id}_{_weapon++}";
                var was = g.Damage;
                g.Damage = was * x.Damage;
                g.AreaBlastDamage *= x.Damage;
                g.DamagePerSec *= x.Damage;
                var o = g._skirmishOverrides;
                var over = "";
                if (o != null && o.TryGetFloatOverride("OVERRIDE_KEY_Damage", out var d))
                {
                    o.SetFloatOverride("OVERRIDE_KEY_Damage", d * x.Damage);
                    over = $" (skirmish {d:0.##}->{d * x.Damage:0.##})";
                }

                if (o != null && o.TryGetFloatOverride("OVERRIDE_KEY_BlastDamage", out var b)) o.SetFloatOverride("OVERRIDE_KEY_BlastDamage", b * x.Damage);
                g.Register();
                w.WeaponSharedData = g;
                log.Add($"{from._identifier} damage {was:0.##}->{g.Damage:0.##}{over}");
            }
        }

        static string Scale(SkirmishOverrideCollection c, ref int hp, float want)
        {
            var was = hp;
            hp = Math.Max(1, (int)Math.Round(want));
            if (c == null || !c.TryGetIntOverride("OVERRIDE_KEY_Health", out var o)) return $"health {was}->{hp}";
            c.SetIntOverride("OVERRIDE_KEY_Health", hp);
            return $"health {was}->{hp} (skirmish {o}->{hp})";
        }

        public static void Removed(EntityRemovedMessage __0)
        {
            if (!On || __0 == null) return;
            try
            {
                var id = __0.Identifier.ToString();
                var key = Key(id);
                if (key == null || !All.TryGetValue(key, out var x))
                {
                    if (Odd.Count < 12 && Odd.Add(id ?? "(null)")) Plugin.Note($"removed, not a fighter: '{id}' {__0.EntityType} {__0.RemovalType}");
                    return;
                }

                if (x.Fell || __0.RemovalType != EntityRemovalType.FatalDamage) return;
                x.Fell = true;
                x.By = (int)__0.AttackerBattleSlotId;
                if (x.Crew == "crew") Pause.Fell();
                Plugin.Note($"{x.Name} ({x.Crew}) fell to slot {x.By}, read from '{id}' {__0.EntityType}");
            }
            catch (Exception e)
            {
                if (Odd.Add("error")) Plugin.Note("removal not readable: " + e.Message);
            }
        }

        /// <summary>The result screen is coming: write down who fell. The winner is the crew that still has somebody.</summary>
        public static void Finished()
        {
            if (!On) return;
            Pause.Over();
            try
            {
                var up = All.Values.Where(f => !f.Fell).Select(f => f.Crew).Distinct().ToList();
                var o = new
                {
                    scenario = _scenario, winner = up.Count == 1 ? up[0] : null,
                    fighters = All.Values.Select(f => new { id = f.Id, name = f.Name, crew = f.Crew, fell = f.Fell, fellToSlot = f.Fell ? f.By : 0 }).ToArray()
                };
                File.WriteAllText(Path.Combine(Plugin.Home, "result.json"), JsonSerializer.Serialize(o, new JsonSerializerOptions { WriteIndented = true }));
                Plugin.Note($"result written: winner {o.winner ?? "nobody"}, {All.Values.Count(f => f.Fell)} of {All.Count} fell");
            }
            catch (Exception e)
            {
                Plugin.L.LogError("gang: no result written: " + e);
            }
        }

        static bool Name(string key, out string text)
        {
            text = null;
            if (!On || key == null || !key.EndsWith("_name", StringComparison.OrdinalIgnoreCase)) return false;
            var k = Key(key);
            if (k == null || !All.TryGetValue(k, out var x)) return false;
            text = x.Name;
            return true;
        }

        public static void Text(string key, ref string __result)
        {
            if (Name(key, out var t)) __result = t;
        }

        public static void HasText(string key, ref bool __result)
        {
            __result = __result || Name(key, out _);
        }
    }
}
