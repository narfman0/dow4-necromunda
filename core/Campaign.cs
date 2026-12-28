using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Gang.Core
{
    /// <summary>Every number of the campaign, from rules.json.</summary>
    public sealed class Rules
    {
        public int StartMoney { get; set; }
        public int CrewSize { get; set; }
        public int XpFight { get; set; }
        public int XpKill { get; set; }
        public int XpWin { get; set; }
        public int XpPerLevel { get; set; }
        public int MaxLevel { get; set; }
        /// <summary>A perk at every so many levels; a stat point at each.</summary>
        public int PerkEvery { get; set; }
        public int MaxStat { get; set; }
        public double GritHealth { get; set; }
        public double AimDamage { get; set; }
        public double PaceSpeed { get; set; }
        public int WitsMoney { get; set; }
        public List<Perk> Perks { get; set; } = new List<Perk>();
        public int WinMoney { get; set; }
        public int LoseMoney { get; set; }
        public int TurfMoney { get; set; }
        public int HireCost { get; set; }
        public int MedicCost { get; set; }
        /// <summary>What a fall costs, in percent; the four add up to 100.</summary>
        public int Fine { get; set; }
        public int Hurt { get; set; }
        public int Scar { get; set; }
        public int Dead { get; set; }
        public int MaxOut { get; set; }
        public double ScarHealth { get; set; }
        public double MinHealth { get; set; }
        /// <summary>Hit points of somebody newly hired.</summary>
        public double HireHealth { get; set; }
    }

    public sealed class Perk
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Text { get; set; }
        public double Health { get; set; }
        public double Damage { get; set; }
        public double Speed { get; set; }
        public int Money { get; set; }
        public int Xp { get; set; }
        public bool Survives { get; set; }
    }

    public sealed class Fighter
    {
        public string Id { get; set; }
        public string Name { get; set; }
        /// <summary>The shipped unit whose body and weapon this fighter has.</summary>
        public string Unit { get; set; }
        /// <summary>Hit points before levels and scars.</summary>
        public double BaseHealth { get; set; }
        public int Xp { get; set; }
        public int Kills { get; set; }
        public int Scars { get; set; }
        /// <summary>Fights still to miss.</summary>
        public int Out { get; set; }
        public bool Dead { get; set; }
        public int Grit { get; set; }
        public int Aim { get; set; }
        public int Pace { get; set; }
        public int Wits { get; set; }
        public List<string> Perks { get; set; } = new List<string>();
        /// <summary>Hard to Bury works once.</summary>
        public bool Buried { get; set; }

        public int Points(Rules r) => Level(r) - Grit - Aim - Pace - Wits;
        public int PerksDue(Rules r) => Math.Min(r.Perks.Count, Level(r) / r.PerkEvery) - Perks.Count;
        public IEnumerable<Perk> Has(Rules r) => r.Perks.Where(p => Perks.Contains(p.Id));

        public bool Train(string stat, Rules r)
        {
            if (Dead || Points(r) <= 0) return false;
            switch (stat)
            {
                case "grit" when Grit < r.MaxStat: Grit++; return true;
                case "aim" when Aim < r.MaxStat: Aim++; return true;
                case "pace" when Pace < r.MaxStat: Pace++; return true;
                case "wits" when Wits < r.MaxStat: Wits++; return true;
                default: return false;
            }
        }

        /// <summary>The two perks on offer. The same two every time it is asked, so nobody can roll again.</summary>
        public List<Perk> Offer(Rules r)
        {
            if (Dead || PerksDue(r) <= 0) return new List<Perk>();
            var h = 17;
            foreach (var c in Id + Perks.Count) h = unchecked(h * 31 + c);
            var dice = new Random(h);
            return r.Perks.Where(p => !Perks.Contains(p.Id)).OrderBy(_ => dice.Next()).Take(2).ToList();
        }

        public bool Learn(string perk, Rules r)
        {
            if (Offer(r).All(p => p.Id != perk)) return false;
            Perks.Add(perk);
            return true;
        }

        public int Level(Rules r) => Math.Min(r.MaxLevel, Xp / r.XpPerLevel);
        public double Health(Rules r) => BaseHealth * Math.Max(r.MinHealth, 1 + Grit * r.GritHealth + Has(r).Sum(p => p.Health) - Scars * r.ScarHealth);
        public double Damage(Rules r) => 1 + Aim * r.AimDamage + Has(r).Sum(p => p.Damage);
        public double Speed(Rules r) => 1 + Pace * r.PaceSpeed + Has(r).Sum(p => p.Speed);
        public bool Ready => !Dead && Out == 0;
    }

    public sealed class Crew
    {
        public int Money { get; set; }
        public int Turf { get; set; } = 1;
        public int Hired { get; set; }
        public List<Fighter> Fighters { get; set; } = new List<Fighter>();
    }

    /// <summary>What a fight leaves behind, whoever fought it: the game or QuickFight.</summary>
    public sealed class Outcome
    {
        /// <summary>Name of the winning crew; null = nobody.</summary>
        public string Winner { get; set; }
        public HashSet<string> Fought { get; set; } = new HashSet<string>();
        public HashSet<string> Fell { get; set; } = new HashSet<string>();
        /// <summary>Kills by fighter id; the game does not tell us yet, QuickFight does.</summary>
        public Dictionary<string, int> Kills { get; set; } = new Dictionary<string, int>();
    }

    public sealed class Campaign
    {
        public int Seed { get; set; }
        public int Turn { get; set; }
        public Dictionary<string, Crew> Crews { get; set; } = new Dictionary<string, Crew>();

        static readonly string[] First = { "Abe", "Bess", "Cole", "Dell", "Etta", "Finch", "Gwen", "Holt", "Ines", "Jude", "Kit", "Lorn", "Mags", "Ned", "Orla", "Pell" };
        static readonly string[] Last = { "Ash", "Brack", "Coyle", "Dunmore", "Eddow", "Farrow", "Grist", "Hask", "Iver", "Jessop", "Kern", "Lodge", "Mott", "Nye" };

        /// <summary>The same dice for the same campaign and turn, so a turn can be replayed after a rule change.</summary>
        public Random Dice(int salt) => new Random(unchecked(Seed * 7919 + Turn * 104729 + salt));

        public List<Fighter> Pick(string crew, Rules r) =>
            Crews[crew].Fighters.Where(f => f.Ready).OrderByDescending(f => f.BaseHealth).ThenByDescending(f => f.Xp).Take(r.CrewSize).ToList();

        /// <summary>Wounds, experience, money and turf after a fight, then the market. Returns what happened, line by line.
        /// The player's crew keeps its stat points and perks for the player to spend.</summary>
        public List<string> Settle(Outcome o, Rules r, string player = null)
        {
            var log = new List<string>();
            var dice = Dice(1);
            foreach (var (name, crew) in Crews)
            {
                var won = o.Winner == name;
                foreach (var f in crew.Fighters.Where(f => !f.Dead))
                {
                    if (!o.Fought.Contains(f.Id))
                    {
                        if (f.Out > 0) f.Out--;
                        continue;
                    }

                    o.Kills.TryGetValue(f.Id, out var kills);
                    var level = f.Level(r);
                    f.Kills += kills;
                    f.Xp += r.XpFight + kills * r.XpKill + (won ? r.XpWin : 0) + f.Has(r).Sum(p => p.Xp);
                    crew.Money += f.Wits * r.WitsMoney + f.Has(r).Sum(p => p.Money);
                    if (o.Fell.Contains(f.Id)) Wound(name, f, r, dice, log);
                    if (!f.Dead && f.Level(r) > level) log.Add($"{name}: {f.Name} reaches level {f.Level(r)}");
                }

                crew.Money += (won ? r.WinMoney : r.LoseMoney) + crew.Turf * r.TurfMoney;
            }

            if (o.Winner != null)
            {
                var loser = Crews.FirstOrDefault(c => c.Key != o.Winner && c.Value.Turf > 0);
                if (loser.Value != null)
                {
                    loser.Value.Turf--;
                    Crews[o.Winner].Turf++;
                    log.Add($"{o.Winner} takes a district from {loser.Key}");
                }
            }

            foreach (var (name, crew) in Crews)
            {
                if (name == player) continue; // hires, treats and trains by hand
                Market(name, crew, r, dice, log);
                Drill(crew, r, dice);
            }

            Turn++;
            return log;
        }

        static void Wound(string crew, Fighter f, Rules r, Random dice, List<string> log)
        {
            var roll = dice.Next(100);
            if (roll < r.Fine) return;
            if (roll < r.Fine + r.Hurt)
            {
                f.Out = dice.Next(1, r.MaxOut + 1);
                log.Add($"{crew}: {f.Name} is out for {f.Out}");
            }
            else if (roll < r.Fine + r.Hurt + r.Scar)
            {
                f.Scars++;
                log.Add($"{crew}: {f.Name} is scarred");
            }
            else if (!f.Buried && f.Has(r).Any(p => p.Survives))
            {
                f.Buried = true;
                f.Scars++;
                log.Add($"{crew}: {f.Name} should be dead, and is only scarred");
            }
            else
            {
                f.Dead = true;
                log.Add($"{crew}: {f.Name} is dead");
            }
        }

        /// <summary>The computer's crews spend their points as they come.</summary>
        static void Drill(Crew crew, Rules r, Random dice)
        {
            var stats = new[] { "grit", "aim", "pace", "wits" };
            foreach (var f in crew.Fighters.Where(f => !f.Dead))
            {
                for (var i = 0; i < 40 && f.Points(r) > 0; i++) f.Train(stats[dice.Next(stats.Length)], r);
                while (f.PerksDue(r) > 0) f.Learn(f.Offer(r)[0].Id, r);
            }
        }

        /// <summary>What the computer's crew does with its money, and a stand-in for the player's choices in simulations.</summary>
        static void Market(string name, Crew crew, Rules r, Random dice, List<string> log)
        {
            for (var f = Hire(name, crew, r, dice); f != null; f = Hire(name, crew, r, dice)) log.Add($"{name}: hires {f.Name}");
            foreach (var f in crew.Fighters.Where(f => !f.Dead && f.Out > 1).OrderByDescending(f => f.Xp))
            {
                if (crew.Money < r.MedicCost + r.HireCost) break;
                Treat(crew, f, r);
            }
        }

        static Fighter Hire(string name, Crew crew, Rules r, Random dice)
        {
            if (crew.Fighters.Count(x => !x.Dead) >= r.CrewSize || crew.Money < r.HireCost) return null;
            crew.Money -= r.HireCost;
            crew.Hired++;
            var f = new Fighter
            {
                // the plugin finds fighters by gang_<crew>_<number>
                Id = $"gang_{name}_{crew.Fighters.Count + 1:00}", Name = First[dice.Next(First.Length)] + " " + Last[dice.Next(Last.Length)],
                Unit = "unit_imp_guardsman_lasgun_default", BaseHealth = r.HireHealth
            };
            crew.Fighters.Add(f);
            return f;
        }

        /// <summary>The player hires somebody; null when the crew is full or the money short.</summary>
        public Fighter Hire(string crew, Rules r) => Hire(crew, Crews[crew], r, Dice(100 + Crews[crew].Hired));

        /// <summary>The medic: one fight less to sit out.</summary>
        public static bool Treat(Crew crew, Fighter f, Rules r)
        {
            if (f.Dead || f.Out <= 0 || crew.Money < r.MedicCost) return false;
            crew.Money -= r.MedicCost;
            f.Out--;
            return true;
        }
    }

    public static class Files
    {
        static readonly JsonSerializerOptions Json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

        public static Rules Rules(string path)
        {
            var r = JsonSerializer.Deserialize<Rules>(File.ReadAllText(path), Json);
            if (r.Fine + r.Hurt + r.Scar + r.Dead != 100) throw new InvalidDataException("fine, hurt, scar and dead must add up to 100");
            return r;
        }

        public static Campaign Load(string path) => JsonSerializer.Deserialize<Campaign>(File.ReadAllText(path), Json);

        public static void Save(Campaign c, string path)
        {
            // never leave half a campaign behind
            File.WriteAllText(path + ".new", JsonSerializer.Serialize(c, Json));
            File.Move(path + ".new", path, true);
        }

        /// <summary>A new campaign from the plugin's roster file.</summary>
        public static Campaign Start(string roster, int seed, Rules r)
        {
            using var d = JsonDocument.Parse(File.ReadAllText(roster));
            var c = new Campaign { Seed = seed };
            foreach (var crew in d.RootElement.GetProperty("crews").EnumerateObject())
                c.Crews[crew.Name] = new Crew
                {
                    Money = r.StartMoney, Turf = 3,
                    Fighters = crew.Value.GetProperty("fighters").EnumerateArray().Select(f => new Fighter
                    {
                        Id = f.GetProperty("id").GetString(), Name = f.GetProperty("name").GetString(),
                        Unit = f.GetProperty("unit").GetString(), BaseHealth = f.GetProperty("health").GetDouble()
                    }).ToList()
                };
            return c;
        }

        /// <summary>The roster for the next fight in the game: who is fit, with today's health. Colours come from the old file.</summary>
        public static string Roster(Campaign c, Rules r, string colours)
        {
            using var d = JsonDocument.Parse(File.ReadAllText(colours));
            var crews = c.Crews.ToDictionary(k => k.Key, k => new
            {
                plate = d.RootElement.GetProperty("crews").GetProperty(k.Key).GetProperty("plate").Clone(),
                cloth = d.RootElement.GetProperty("crews").GetProperty(k.Key).GetProperty("cloth").Clone(),
                fighters = c.Pick(k.Key, r).Select(f => new { id = f.Id, name = f.Name, unit = f.Unit, health = Math.Round(f.Health(r)), damage = Math.Round(f.Damage(r), 2), speed = Math.Round(f.Speed(r), 2) }).ToArray()
            });
            return JsonSerializer.Serialize(new { crews }, Json);
        }

        /// <summary>result.json as the plugin writes it. The winner is the crew with somebody left when the other has nobody.</summary>
        public static Outcome Result(string path)
        {
            using var d = JsonDocument.Parse(File.ReadAllText(path));
            var o = new Outcome();
            var left = new Dictionary<string, int>();
            foreach (var f in d.RootElement.GetProperty("fighters").EnumerateArray())
            {
                string id = f.GetProperty("id").GetString(), crew = f.GetProperty("crew").GetString();
                var fell = f.GetProperty("fell").GetBoolean();
                o.Fought.Add(id);
                if (fell) o.Fell.Add(id);
                left[crew] = (left.TryGetValue(crew, out var n) ? n : 0) + (fell ? 0 : 1);
            }

            var up = left.Where(x => x.Value > 0).ToList();
            if (up.Count == 1 && left.Count > 1) o.Winner = up[0].Key;
            return o;
        }
    }
}
