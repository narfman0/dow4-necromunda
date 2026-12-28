using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Gang.Core
{
    static class Program
    {
        const string Help = @"gang new <campaign.json> <roster.json> [seed]      start a campaign
gang show <campaign.json>                          who is in it
gang roster <campaign.json> <roster.json>          write the next fight's roster (keeps the file's colours)
gang apply <campaign.json> <result.json>           take over a fight played in the game
gang train <campaign.json> <fighter id> <stat>       spend a point: grit, aim, pace or wits
gang perk <campaign.json> <fighter id> [perk id]    see the two on offer, or take one
gang play <campaign.json> [turns]                  play turns with the quick stand-in fight
gang balance <roster.json> [campaigns] [turns]     many campaigns, averages
gang test <roster.json>                            check the rules
Rules: rules.json beside the program, or GANG_RULES=<file>";

        static int Main(string[] a)
        {
            try
            {
                var rules = Files.Rules(Environment.GetEnvironmentVariable("GANG_RULES") ?? Path.Combine(AppContext.BaseDirectory, "rules.json"));
                int N(int i, int d) => a.Length > i ? int.Parse(a[i]) : d;
                switch (a.Length > 1 ? a[0] : "")
                {
                    case "new" when a.Length > 2:
                        if (File.Exists(a[1])) throw new IOException(a[1] + " exists already");
                        Files.Save(Files.Start(a[2], N(3, 1), rules), a[1]);
                        return 0;
                    case "show": Show(Files.Load(a[1]), rules); return 0;
                    case "roster" when a.Length > 2: File.WriteAllText(a[2], Files.Roster(Files.Load(a[1]), rules, a[2])); return 0;
                    case "apply" when a.Length > 2: return Turn(a[1], rules, 1, _ => Files.Result(a[2]), "crew");
                    case "train" when a.Length > 3: return Change(a[1], a[2], f => f.Train(a[3], rules), "no point to spend there");
                    case "perk" when a.Length > 3: return Change(a[1], a[2], f => f.Learn(a[3], rules), "that perk is not on offer");
                    case "perk" when a.Length > 2:
                        foreach (var p in Find(Files.Load(a[1]), a[2]).Offer(rules)) Console.WriteLine($"{p.Id,-14} {p.Name}: {p.Text}");
                        return 0;
                    case "play": return Turn(a[1], rules, N(2, 1), c => QuickFight.Run(c, rules));
                    case "balance": Balance(a[1], rules, N(2, 1000), N(3, 12)); return 0;
                    case "test": return Tests.Run(a[1], rules);
                    default: Console.WriteLine(Help); return 2;
                }
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is System.Text.Json.JsonException || e is FormatException)
            {
                Console.Error.WriteLine(e.Message);
                return 1;
            }
        }

        static Fighter Find(Campaign c, string id) =>
            c.Crews.Values.SelectMany(x => x.Fighters).FirstOrDefault(f => f.Id == id) ?? throw new InvalidDataException("no fighter " + id);

        static int Change(string path, string id, Func<Fighter, bool> how, string no)
        {
            var c = Files.Load(path);
            if (!how(Find(c, id))) throw new InvalidDataException(no);
            Files.Save(c, path);
            return 0;
        }

        static int Turn(string path, Rules r, int turns, Func<Campaign, Outcome> fight, string player = null)
        {
            var c = Files.Load(path);
            for (var i = 0; i < turns; i++)
            {
                var o = fight(c);
                var known = c.Crews.Values.SelectMany(x => x.Fighters).Where(f => f.Ready).Select(f => f.Id).ToHashSet();
                var odd = o.Fought.Where(id => !known.Contains(id)).ToList();
                if (odd.Count > 0) throw new InvalidDataException("this result is not from this turn: " + string.Join(", ", odd));
                Console.WriteLine($"turn {c.Turn + 1}: {o.Winner ?? "nobody"} wins, {o.Fell.Count} of {o.Fought.Count} fell");
                foreach (var l in c.Settle(o, r, player)) Console.WriteLine("  " + l);
            }

            Files.Save(c, path);
            return 0;
        }

        static void Show(Campaign c, Rules r)
        {
            Console.WriteLine($"turn {c.Turn}");
            foreach (var (name, crew) in c.Crews)
            {
                Console.WriteLine($"{name}: {crew.Money} money, {crew.Turf} districts, {crew.Fighters.Count(f => f.Dead)} dead");
                foreach (var f in crew.Fighters.Where(f => !f.Dead))
                    Console.WriteLine($"  {f.Name,-16} level {f.Level(r)}  kills {f.Kills,2}  scars {f.Scars}  health {f.Health(r):0}  grit {f.Grit} aim {f.Aim} pace {f.Pace} wits {f.Wits}{string.Concat(f.Has(r).Select(p => "  " + p.Name))}{(f.Points(r) > 0 ? $"  {f.Points(r)} to spend" : "")}{(f.Offer(r).Count > 0 ? "  perk to choose" : "")}{(f.Out > 0 ? "  out for " + f.Out : "")}");
            }
        }

        static void Balance(string roster, Rules r, int campaigns, int turns)
        {
            var clock = Stopwatch.StartNew();
            double wins = 0, draws = 0, dead = 0, first = 0, money = 0, level = 0, shortest = 0, swept = 0;
            var crew = "";
            for (var i = 0; i < campaigns; i++)
            {
                var c = Files.Start(roster, i, r);
                crew = c.Crews.Keys.First();
                var least = r.CrewSize;
                for (var t = 0; t < turns; t++)
                {
                    least = Math.Min(least, c.Pick(crew, r).Count);
                    var o = QuickFight.Run(c, r);
                    if (o.Winner == crew) wins++;
                    if (o.Winner == null) draws++;
                    c.Settle(o, r);
                }

                var x = c.Crews[crew];
                dead += x.Fighters.Count(f => f.Dead);
                first += x.Fighters.Take(r.CrewSize).Count(f => !f.Dead);
                money += x.Money;
                level += x.Fighters.Where(f => !f.Dead).Select(f => (double)f.Level(r)).DefaultIfEmpty().Average();
                shortest += least;
                if (c.Crews.Values.Any(k => k.Turf == 0)) swept++;
            }

            double n = campaigns;
            Console.WriteLine($"{campaigns} campaigns of {turns} turns in {clock.ElapsedMilliseconds} ms, seen from '{crew}'");
            Console.WriteLine($"  fights won {100 * wins / n / turns:0.0} %, drawn {100 * draws / n / turns:0.0} %");
            Console.WriteLine($"  dead {dead / n:0.0}, first crew still alive {first / n:0.0} of {r.CrewSize}, average level {level / n:0.0}");
            Console.WriteLine($"  money at the end {money / n:0}, fewest fighters fit in any fight {shortest / n:0.0}");
            Console.WriteLine($"  one side without turf at the end: {100 * swept / n:0} %");
        }
    }

    static class Tests
    {
        internal static int Run(string roster, Rules r)
        {
            int bad = 0, n = 0;
            void Check(string what, bool ok)
            {
                n++;
                if (ok) return;
                bad++;
                Console.WriteLine("FAILED: " + what);
            }

            var c = Files.Start(roster, 5, r);
            var (a, b) = (c.Crews.Keys.First(), c.Crews.Keys.Last());
            Check("two crews of the right size", c.Crews.Count == 2 && c.Crews.Values.All(x => x.Fighters.Count == r.CrewSize));

            // the same seed gives the same campaign
            string Play(int seed)
            {
                var x = Files.Start(roster, seed, r);
                var l = new List<string>();
                for (var i = 0; i < 10; i++) l.AddRange(x.Settle(QuickFight.Run(x, r), r));
                return string.Join("|", l);
            }

            Check("same seed, same campaign", Play(3) == Play(3));
            Check("another seed, another campaign", Play(3) != Play(4));

            // winner, money, turf, experience
            var o = new Outcome { Winner = a };
            foreach (var f in c.Crews.Values.SelectMany(x => x.Fighters)) o.Fought.Add(f.Id);
            var ace = c.Crews[a].Fighters[0];
            o.Kills[ace.Id] = 3;
            int turf = c.Crews[a].Turf, money = c.Crews[a].Money;
            c.Settle(o, r);
            Check("the winner takes a district", c.Crews[a].Turf == turf + 1 && c.Crews[b].Turf == turf - 1);
            Check("the winner is paid", c.Crews[a].Money == money + r.WinMoney + turf * r.TurfMoney);
            Check("experience for the fight, the kills and the win", ace.Xp == r.XpFight + 3 * r.XpKill + r.XpWin);
            Check("nobody who stood is hurt", c.Crews.Values.SelectMany(x => x.Fighters).All(f => f.Ready && f.Scars == 0));

            // levels: a point each, a perk every second one, both spent once
            var up = c.Crews[b].Fighters[0];
            up.Xp = 2 * r.XpPerLevel;
            Check("two levels give two points and a perk", up.Points(r) == 2 && up.PerksDue(r) == 1);
            double health = up.Health(r), damage = up.Damage(r);
            Check("training works", up.Train("grit", r) && up.Train("aim", r) && up.Health(r) > health && up.Damage(r) > damage);
            Check("a point is spent once", !up.Train("aim", r));
            Check("no such stat", !up.Train("luck", r));
            var offer = up.Offer(r).Select(p => p.Id).ToList();
            Check("the offer does not change by asking", offer.Count == 2 && offer.SequenceEqual(up.Offer(r).Select(p => p.Id)));
            Check("only perks on offer", !up.Learn(r.Perks.First(p => !offer.Contains(p.Id)).Id, r) && up.Learn(offer[0], r) && !up.Learn(offer[1], r));
            var mine = Files.Start(roster, 5, r);
            mine.Crews[a].Fighters[0].Xp = mine.Crews[b].Fighters[0].Xp = r.XpPerLevel;
            mine.Settle(new Outcome(), r, a);
            Check("the player's points wait for the player", mine.Crews[a].Fighters[0].Points(r) == 1 && mine.Crews[b].Fighters[0].Points(r) == 0);

            // hiring and the medic, by hand
            mine.Crews[a].Money = r.HireCost + r.MedicCost;
            Check("a full crew hires nobody", mine.Hire(a, r) == null);
            mine.Crews[a].Fighters[9].Dead = true;
            Check("hiring costs money", mine.Hire(a, r) != null && mine.Crews[a].Money == r.MedicCost);
            mine.Crews[a].Fighters[1].Out = 2;
            Check("the medic costs money and helps", Campaign.Treat(mine.Crews[a], mine.Crews[a].Fighters[1], r) && mine.Crews[a].Fighters[1].Out == 1 && mine.Crews[a].Money == 0);
            Check("no money, no medic", !Campaign.Treat(mine.Crews[a], mine.Crews[a].Fighters[1], r));

            // the dead stay dead and are never picked; the wounded sit out their fights
            c = Files.Start(roster, 5, r);
            var gone = c.Crews[a].Fighters[1];
            var hurt = c.Crews[a].Fighters[2];
            gone.Dead = true;
            hurt.Out = 2;
            for (var i = 0; i < 2; i++)
            {
                Check("dead and wounded are not picked", !c.Pick(a, r).Contains(gone) && !c.Pick(a, r).Contains(hurt));
                hurt.Out = 2 - i;
                c.Settle(new Outcome(), r);
            }

            Check("the wounded come back", hurt.Out == 0);
            Check("the dead do not", gone.Dead && gone.Xp == 0);

            // falls end as the rules say
            int fine = 0, dead = 0, all = 0;
            for (var seed = 0; seed < 400; seed++)
            {
                var x = Files.Start(roster, seed, r);
                var fall = new Outcome();
                foreach (var f in x.Crews[a].Fighters)
                {
                    fall.Fought.Add(f.Id);
                    fall.Fell.Add(f.Id);
                }

                x.Crews[a].Money = -10000;
                x.Settle(fall, r);
                all += r.CrewSize;
                fine += x.Crews[a].Fighters.Count(f => f.Ready && f.Scars == 0);
                dead += x.Crews[a].Fighters.Count(f => f.Dead);
            }

            Check("share of falls without a wound", Math.Abs(100.0 * fine / all - r.Fine) < 3);
            Check("share of deadly falls", Math.Abs(100.0 * dead / all - r.Dead) < 2);

            // equal crews win equally often; ids stay unique and readable for the plugin
            int won = 0, fought = 0;
            var ids = true;
            for (var seed = 0; seed < 2000; seed++)
            {
                var x = Files.Start(roster, seed, r);
                var q = QuickFight.Run(x, r);
                if (q.Winner == null) continue;
                fought++;
                if (q.Winner == a) won++;
                if (seed >= 50) continue;
                for (var i = 0; i < 15; i++) x.Settle(QuickFight.Run(x, r), r);
                var l = x.Crews.Values.SelectMany(k => k.Fighters).Select(f => f.Id).ToList();
                ids &= l.Distinct().Count() == l.Count && l.All(id => System.Text.RegularExpressions.Regex.IsMatch(id, "^gang_[a-z]+_[0-9]+$"));
            }

            Check($"equal crews are equal ({100.0 * won / fought:0.0} %)", Math.Abs(100.0 * won / fought - 50) < 4);
            Check("fighter ids are unique and in the plugin's form", ids);

            // out to files and back
            var dir = Path.Combine(Path.GetTempPath(), "gang-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                c = Files.Start(roster, 9, r);
                for (var i = 0; i < 5; i++) c.Settle(QuickFight.Run(c, r), r);
                var p = Path.Combine(dir, "c.json");
                Files.Save(c, p);
                var back = Files.Load(p);
                Files.Save(back, p + "2");
                Check("saving and loading changes nothing", File.ReadAllText(p) == File.ReadAllText(p + "2"));
                File.WriteAllText(p + "3", Files.Roster(back, r, roster));
                var next = Files.Start(p + "3", 1, r);
                Check("the next roster holds exactly the fit", next.Crews[a].Fighters.Select(f => f.Id).SequenceEqual(c.Pick(a, r).Select(f => f.Id)));
                var men = back.Crews.SelectMany(k => c.Pick(k.Key, r).Select(f => $"{{\"id\":\"{f.Id}\",\"crew\":\"{k.Key}\",\"fell\":{(k.Key == b ? "true" : "false")}}}"));
                File.WriteAllText(p + "4", "{\"fighters\":[" + string.Join(",", men) + "]}");
                var res = Files.Result(p + "4");
                Check("a result from the game names winner and fallen", res.Winner == a && res.Fell.Count == c.Pick(b, r).Count);
            }
            finally
            {
                Directory.Delete(dir, true);
            }

            Console.WriteLine(bad == 0 ? $"all {n} checks passed" : $"{bad} of {n} checks failed");
            return bad == 0 ? 0 : 1;
        }
    }
}
