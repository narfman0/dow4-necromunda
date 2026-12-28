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
            if (File.Exists(Path.Combine(Home, "screentest")))
                Hook(typeof(KingArt.UI.ViewModels.MatchResultViewModel), "SetUpButtonStates", typeof(ScreenTest), post: nameof(ScreenTest.Results));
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
        /// <summary>Id of the fighter whose weapon did it, null when the game does not say.</summary>
        internal string Killer;
    }

    internal static class Fight
    {
        static readonly Regex Ours = new Regex("gang_[a-z]+_[0-9]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        internal static readonly Dictionary<string, Fighter> All = new Dictionary<string, Fighter>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Odd = new HashSet<string>();
        /// <summary>Unit entity -> weapon that killed its body, for bodies the game has put back under their stock name.</summary>
        static readonly Dictionary<int, string> Shot = new Dictionary<int, string>();
        internal static bool On;
        static string _scenario, _ticket;

        /// <summary>The fighter key inside any id made here (unit_gang_crew_01, md_gang_crew_01_1), else null.</summary>
        internal static string Key(string id)
        {
            if (id == null) return null;
            var m = Ours.Match(id);
            return m.Success ? m.Value.ToLowerInvariant() : null;
        }

        public static void Setup(KingArt.GameLib.Game __instance, KingArt.BattleLib.Config.ScenarioConfig __1, KingArt.BattleLib.Config.BattlePlanConfig __3, bool __5)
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
                Shot.Clear();
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Plugin.Home, "roster.json")));
                _ticket = doc.RootElement.TryGetProperty("ticket", out var t) ? t.GetString() : null;
                File.Delete(Path.Combine(Plugin.Home, "result.json")); // an old result must never pass for this fight's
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

                Seat(__3);
                On = true;
                Plugin.Note($"{All.Count} fighters ready for {_scenario}");
            }
            catch (Exception e)
            {
                Plugin.L.LogError("gang: the crews could not be made: " + e);
            }
        }

        static IntPtr _plan;
        static readonly List<(Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.BattlePlan.AbstractScriptingActionConfig> from, int at, KingArt.BattleLib.BattlePlan.AbstractScriptingActionConfig what)> Empty =
            new List<(Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.BattlePlan.AbstractScriptingActionConfig>, int, KingArt.BattleLib.BattlePlan.AbstractScriptingActionConfig)>();

        /// <summary>The mission is built once with ten places a side. Today's fighters take them in order, places left over go.</summary>
        static void Seat(KingArt.BattleLib.Config.BattlePlanConfig plan)
        {
            if (plan.Pointer == _plan)
                for (var i = Empty.Count - 1; i >= 0; i--)
                    Empty[i].from.Insert(Empty[i].at, Empty[i].what); // the same plan again: last fight's empty places come back, before the attack order
            Empty.Clear();
            _plan = plan.Pointer;
            var wait = new Dictionary<int, Queue<Fighter>>
            {
                [1] = new Queue<Fighter>(All.Values.Where(f => f.Crew == "crew")), [2] = new Queue<Fighter>(All.Values.Where(f => f.Crew == "rivals"))
            };
            var seated = 0;
            var triggers = plan.Data.Triggers;
            for (var i = 0; i < triggers.Count; i++)
            {
                var list = triggers[i].Actions;
                if (list == null) continue;
                for (var k = 0; k < list.Count; k++)
                {
                    var spawn = list[k].TryCast<KingArt.BattleLib.BattlePlan.SpawnUnitScriptingActionConfig>();
                    if (spawn == null || Key(spawn.UnitIdentifier) == null || !wait.TryGetValue((int)spawn.BattleSlotId, out var q)) continue;
                    if (q.Count > 0)
                    {
                        spawn.UnitIdentifier = "unit_" + q.Dequeue().Id;
                        seated++;
                        continue;
                    }

                    Empty.Add((list, k, list[k]));
                    list.RemoveAt(k--);
                }
            }

            Plugin.Note($"{seated} places taken, {Empty.Count} left empty");
            if (wait.Values.Any(q => q.Count > 0)) throw new Exception("more fighters than places");
        }

        const string Rifle = "unit_imp_guardsman_lasgun_default";

        /// <summary>The shipped unit by its name. Weapon squads are registered as "-max" and "-mild"; without any of them a
        /// rifleman stands in, because a fight with a wrong gun is better than a battle without crews.</summary>
        static UnitData Donor(string name)
        {
            foreach (var n in new[] { name, name + "-max", name + "-mild" })
                if (UnitData.TryGetData(n, out var u) && u != null)
                {
                    if (n != name && Odd.Add(n)) Plugin.Note($"{name} is {n} here");
                    return u;
                }

            if (Odd.Add(name))
            {
                var known = new List<string>();
                foreach (var e in UnitData.AllEntries())
                    if (e != null && e._identifier != null && e._identifier.Contains("imp_guardsman")) known.Add(e._identifier);
                Plugin.L.LogWarning($"gang: NO UNIT {name}, a rifleman stands in; known: {string.Join(", ", known)}");
            }

            if (!UnitData.TryGetData(Rifle, out var plain)) throw new Exception("no unit " + Rifle);
            return plain;
        }

        static void Make(Fighter x)
        {
            var id = "unit_" + x.Id;
            var src = Donor(x.Donor);
            var u = U.Instantiate(src);
            if (u.SimulationData.Pointer == src.SimulationData.Pointer) throw new Exception("shallow unit copy");
            u.name = u._identifier = id;
            u.SpawnlordTags?.Clear();
            var log = new List<string>();
            // a weapon squad is one man with the weapon among riflemen: keep the one the unit is named after
            var gun = x.Donor.Substring(x.Donor.LastIndexOf('_') + 1);
            var armed = -1;
            for (var i = 0; i < u.Models.Count; i++)
                if (u.Models[i].Model._identifier.EndsWith("_" + gun, StringComparison.Ordinal)) armed = i;
            if (armed >= 0 && u.Models.Count > 1)
            {
                log.Add($"only {u.Models[armed].Model._identifier} of {u.Models.Count} kinds");
                for (var i = u.Models.Count - 1; i >= 0; i--)
                    if (i != armed) u.Models.RemoveAt(i);
            }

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
            if (list == null || list._list == null) return; // a copy even at plain damage: its name tells who made a kill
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
                if (x.Damage != 1f && g.Projectile != null) g.Projectile = Shell(x, g.Projectile, log);
                g.Register();
                w.WeaponSharedData = g;
                log.Add($"{from._identifier} damage {was:0.##}->{g.Damage:0.##}{over}");
            }
        }

        /// <summary>A grenade carries its own damage, the launcher has none. Register makes the explosion from these numbers.</summary>
        static ProjectileData Shell(Fighter x, ProjectileData from, List<string> log)
        {
            var q = U.Instantiate(from);
            var d = q.SimulationData;
            if (d == null || from.SimulationData == null || d.Pointer == from.SimulationData.Pointer)
            {
                log.Add(from._identifier + ": shared numbers, not scaled");
                return from;
            }

            q.name = q._identifier = $"prj_{x.Id}_{_weapon++}";
            float hit = d._impactDamage, blast = d._blastDamage;
            d._impactDamage = hit * x.Damage;
            d._blastDamage = blast * x.Damage;
            var o = d._skirmishOverrides;
            foreach (var k in new[] { "OVERRIDE_KEY_ImpactDamage", "OVERRIDE_KEY_BlastDamage" })
                if (o != null && o.TryGetFloatOverride(k, out var v)) o.SetFloatOverride(k, v * x.Damage);
            q.Register();
            log.Add($"{from._identifier} impact {hit:0.##}->{d._impactDamage:0.##} blast {blast:0.##}->{d._blastDamage:0.##}");
            return q;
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
                    if (__0.RemovalType == EntityRemovalType.FatalDamage && Key(__0.AttackerWeaponIdentifierOnDeath) != null)
                    {
                        Shot[__0.TopEntityId] = __0.AttackerWeaponIdentifierOnDeath;
                        Plugin.Note($"stock body '{id}' of unit #{__0.TopEntityId} fell to '{__0.AttackerWeaponIdentifierOnDeath}'");
                    }

                    if (Odd.Count < 12 && Odd.Add(id ?? "(null)")) Plugin.Note($"removed, not a fighter: '{id}' {__0.EntityType} {__0.RemovalType}");
                    return;
                }

                if (__0.RemovalType != EntityRemovalType.FatalDamage)
                {
                    Plugin.Note($"{x.Name}: '{id}' {__0.EntityType} gone by {__0.RemovalType}");
                    return;
                }

                if (x.Fell && x.Killer != null) return;
                var again = x.Fell; // the unit's message can come before its body's
                x.Fell = true;
                x.By = (int)__0.AttackerBattleSlotId;
                var gun = __0.AttackerWeaponIdentifierOnDeath;
                if (Key(gun) == null && Shot.TryGetValue(__0.EntityId, out var seen)) gun = seen;
                var by = Key(gun);
                if (by != null && All.TryGetValue(by, out var k) && k.Crew != x.Crew) x.Killer = k.Id;
                if (again && x.Killer == null) return;
                if (x.Crew == "crew" && !again) Pause.Fell();
                Plugin.Note($"{x.Name} ({x.Crew}) fell to {(x.Killer == null ? "slot " + x.By : All[x.Killer].Name)} (weapon '{gun}'), read from '{id}' {__0.EntityType}");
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
                    scenario = _scenario, ticket = _ticket, winner = up.Count == 1 ? up[0] : null,
                    fighters = All.Values.Select(f => new { id = f.Id, name = f.Name, crew = f.Crew, fell = f.Fell, fellToSlot = f.Fell ? f.By : 0, killer = f.Killer }).ToArray()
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
