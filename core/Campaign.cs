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
        public double LeaderHealth { get; set; }
        public double ChampionHealth { get; set; }
        /// <summary>Fighters in a new gang.</summary>
        public int StartCrew { get; set; }
        /// <summary>Paid per fight for every district a crew holds less than the average, so that losing is not the end.</summary>
        public int UnderdogMoney { get; set; }
        /// <summary>What a gang saves on the gear it likes.</summary>
        public double LikesDiscount { get; set; }
        public List<Gear> Gear { get; set; } = new List<Gear>();
    }

    /// <summary>One thing to carry. A weapon also names the shipped unit that holds it.</summary>
    public sealed class Gear
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Text { get; set; }
        /// <summary>weapon, armour or extra: one of each per fighter.</summary>
        public string Slot { get; set; }
        public int Cost { get; set; }
        public string Unit { get; set; }
        public double Health { get; set; }
        public double Damage { get; set; }
        public double Speed { get; set; }
        public int Heals { get; set; }
    }

    /// <summary>A gang to play or to meet, from gangs.json.</summary>
    public sealed class GangType
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Style { get; set; }
        public string About { get; set; }
        public double[] Plate { get; set; }
        public double[] Cloth { get; set; }
        public double Health { get; set; } = 1;
        public double Damage { get; set; } = 1;
        public double Speed { get; set; } = 1;
        /// <summary>What two of its first gangers carry.</summary>
        public string Weapon { get; set; }
        public List<string> Likes { get; set; } = new List<string>();
        public string Leader { get; set; }
        public List<string> Champions { get; set; } = new List<string>();
        public List<string> First { get; set; } = new List<string>();
        public List<string> Last { get; set; } = new List<string>();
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
        public double BaseDamage { get; set; } = 1;
        public double BaseSpeed { get; set; } = 1;
        /// <summary>Leader, champion or ganger.</summary>
        public string Role { get; set; } = "ganger";
        /// <summary>Gear ids by slot.</summary>
        public Dictionary<string, string> Loadout { get; set; } = new Dictionary<string, string>();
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
        public IEnumerable<Gear> Carries(Rules r) => r.Gear.Where(g => Loadout.TryGetValue(g.Slot, out var id) && id == g.Id);
        public double Health(Rules r) => BaseHealth * Math.Max(r.MinHealth, 1 + Grit * r.GritHealth + Has(r).Sum(p => p.Health) + Carries(r).Sum(g => g.Health) - Scars * r.ScarHealth);
        public double Damage(Rules r) => BaseDamage * (1 + Aim * r.AimDamage + Has(r).Sum(p => p.Damage) + Carries(r).Sum(g => g.Damage));
        public double Speed(Rules r) => BaseSpeed * (1 + Pace * r.PaceSpeed + Has(r).Sum(p => p.Speed) + Carries(r).Sum(g => g.Speed));
        /// <summary>The body in the game. Leaders and champions have their own weapon; a ganger's body goes with the weapon.</summary>
        public string Body(Rules r) => Role == "ganger" ? Carries(r).FirstOrDefault(g => g.Unit != null)?.Unit ?? Unit : Unit;
        public bool CanCarry(Gear g) => !Dead && (g.Slot != "weapon" || Role == "ganger");
        public bool Ready => !Dead && Out == 0;
    }

    public sealed class Crew
    {
        public int Money { get; set; }
        public int Turf { get; set; } = 1;
        public int Hired { get; set; }
        /// <summary>The gang type's id; null in the old two-crew files.</summary>
        public string Gang { get; set; }
        public string Name { get; set; }
        /// <summary>Gear nobody carries.</summary>
        public List<string> Stash { get; set; } = new List<string>();
        public List<Fighter> Fighters { get; set; } = new List<Fighter>();

        public int Price(Gear g, GangType t, Rules r) => t != null && t.Likes.Contains(g.Id) ? (int)Math.Round(g.Cost * (1 - r.LikesDiscount)) : g.Cost;

        /// <summary>Buys a piece into the stash.</summary>
        public bool Buy(Gear g, GangType t, Rules r)
        {
            if (g.Cost <= 0 || Money < Price(g, t, r)) return false;
            Money -= Price(g, t, r);
            Stash.Add(g.Id);
            return true;
        }

        /// <summary>From the stash to a fighter; what he had in that slot goes back.</summary>
        public bool Equip(Fighter f, Gear g)
        {
            if (!f.CanCarry(g) || (g.Cost > 0 && !Stash.Remove(g.Id))) return false;
            Strip(f, g.Slot);
            f.Loadout[g.Slot] = g.Id;
            return true;
        }

        public bool Strip(Fighter f, string slot)
        {
            if (!f.Loadout.Remove(slot, out var had)) return false;
            if (had != "rifle") Stash.Add(had); // everybody has a rifle
            return true;
        }
    }

    /// <summary>What a fight leaves behind, whoever fought it: the game or QuickFight.</summary>
    public sealed class Outcome
    {
        /// <summary>Name of the winning crew; null = nobody.</summary>
        public string Winner { get; set; }
        public HashSet<string> Fought { get; set; } = new HashSet<string>();
        public HashSet<string> Fell { get; set; } = new HashSet<string>();
        /// <summary>Kills by fighter id.</summary>
        public Dictionary<string, int> Kills { get; set; } = new Dictionary<string, int>();
    }

    public sealed class Campaign
    {
        public int Seed { get; set; }
        public int Turn { get; set; }
        /// <summary>Who the player meets next.</summary>
        public string Opponent { get; set; }
        /// <summary>Goes into the fight and comes back with its result: a result counts once, and only for its own turn.</summary>
        public string Ticket => $"{Seed}-{Turn}-{Opponent}";
        /// <summary>Gang types by id. Not saved: gangs.json is the source.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public Dictionary<string, GangType> Types { get; set; } = new Dictionary<string, GangType>();
        public GangType TypeOf(Crew c) => c.Gang != null && Types.TryGetValue(c.Gang, out var t) ? t : null;
        public Dictionary<string, Crew> Crews { get; set; } = new Dictionary<string, Crew>();

        static readonly string[] First = { "Abe", "Bess", "Cole", "Dell", "Etta", "Finch", "Gwen", "Holt", "Ines", "Jude", "Kit", "Lorn", "Mags", "Ned", "Orla", "Pell" };
        static readonly string[] Last = { "Ash", "Brack", "Coyle", "Dunmore", "Eddow", "Farrow", "Grist", "Hask", "Iver", "Jessop", "Kern", "Lodge", "Mott", "Nye" };

        /// <summary>The same dice for the same campaign and turn, so a turn can be replayed after a rule change.</summary>
        public Random Dice(int salt) => new Random(unchecked(Seed * 7919 + Turn * 104729 + salt));

        public List<Fighter> Pick(string crew, Rules r) =>
            Crews[crew].Fighters.Where(f => f.Ready).OrderByDescending(f => f.BaseHealth).ThenByDescending(f => f.Xp).Take(r.CrewSize).ToList();

        /// <summary>Wounds, experience, money and turf after a fight, then the market. Returns what happened, line by line.
        /// The player's crew keeps its stat points and perks for the player to spend.</summary>
        public List<string> Settle(Outcome o, Rules r, string player = null) => Settle(new[] { o }, r, player);

        /// <summary>The player's fight, and the fights the other gangs had among themselves meanwhile.</summary>
        public List<string> Settle(IReadOnlyList<Outcome> all, Rules r, string player = null)
        {
            var average = Crews.Values.Average(c => c.Turf);
            var log = new List<string>();
            var dice = Dice(1);
            foreach (var (name, crew) in Crews)
            {
                var o = all.FirstOrDefault(x => crew.Fighters.Any(f => x.Fought.Contains(f.Id))) ?? (all.Count == 1 ? all[0] : new Outcome());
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
                    if (o.Fell.Contains(f.Id)) Wound(Title(name), f, r, dice, log);
                    if (!f.Dead && f.Level(r) > level) log.Add($"{Title(name)}: {f.Name} reaches level {f.Level(r)}");
                }

                crew.Money += (won ? r.WinMoney : r.LoseMoney) + crew.Turf * r.TurfMoney + (int)(Math.Max(0, average - crew.Turf) * r.UnderdogMoney);
            }

            foreach (var o in all.Where(x => x.Winner != null))
            {
                var loser = Crews.FirstOrDefault(c => c.Key != o.Winner && c.Value.Turf > 0 && c.Value.Fighters.Any(f => o.Fought.Contains(f.Id)));
                if (loser.Value != null)
                {
                    loser.Value.Turf--;
                    Crews[o.Winner].Turf++;
                    log.Add($"{Title(o.Winner)} takes a district from {Title(loser.Key)}");
                }
            }

            foreach (var (name, crew) in Crews)
            {
                if (name == player) continue; // hires, treats and trains by hand
                Market(name, crew, r, dice, log);
                Drill(crew, r, dice);
            }

            Turn++;
            Opponent = null;
            return log;
        }

        string Title(string crew) => Crews[crew].Name ?? crew;

        /// <summary>The player's result plus a quick fight between the gangs that were not in it.</summary>
        public List<string> EndTurn(Outcome o, Rules r, string player)
        {
            var idle = Crews.Where(c => !c.Value.Fighters.Any(f => o.Fought.Contains(f.Id))).Select(c => c.Key).ToList();
            var all = new List<Outcome> { o };
            for (var i = 0; i + 1 < idle.Count; i += 2) all.Add(QuickFight.Run(this, r, 50 + i, idle[i], idle[i + 1]));
            return Settle(all, r, player);
        }

        static void Wound(string crew, Fighter f, Rules r, Random dice, List<string> log)
        {
            var roll = dice.Next(100);
            if (roll < r.Fine) return;
            if (roll < r.Fine + r.Hurt)
            {
                f.Out = Math.Max(0, dice.Next(1, r.MaxOut + 1) - f.Carries(r).Sum(g => g.Heals));
                log.Add(f.Out > 0 ? $"{crew}: {f.Name} is out for {f.Out}" : $"{crew}: {f.Name} is patched up on the spot");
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
        void Market(string name, Crew crew, Rules r, Random dice, List<string> log)
        {
            var type = TypeOf(crew);
            for (var f = Hire(name, crew, r, dice); f != null; f = Hire(name, crew, r, dice)) log.Add($"{Title(name)}: hires {f.Name}");
            foreach (var f in crew.Fighters.Where(f => !f.Dead && f.Out > 1).OrderByDescending(f => f.Xp))
            {
                if (crew.Money < r.MedicCost + r.HireCost) break;
                Treat(crew, f, r);
            }

            if (type == null) return;
            // one piece a turn, with enough left to replace somebody
            var wish = r.Gear.Where(g => g.Cost > 0 && crew.Money >= crew.Price(g, type, r) + r.HireCost).OrderByDescending(g => type.Likes.Contains(g.Id)).ThenBy(_ => dice.Next()).FirstOrDefault();
            var who = wish == null ? null : crew.Fighters.Where(f => f.CanCarry(wish) && (!f.Loadout.TryGetValue(wish.Slot, out var has) || has == "rifle")).OrderByDescending(f => f.Xp).FirstOrDefault();
            if (who != null && crew.Buy(wish, type, r) && crew.Equip(who, wish)) log.Add($"{Title(name)}: {who.Name} gets a {wish.Name.ToLowerInvariant()}");
        }

        Fighter Hire(string name, Crew crew, Rules r, Random dice)
        {
            if (crew.Fighters.Count(x => !x.Dead) >= r.CrewSize || crew.Money < r.HireCost) return null;
            crew.Money -= r.HireCost;
            crew.Hired++;
            var f = Recruit(name, crew, "ganger", r, dice);
            crew.Fighters.Add(f);
            return f;
        }

        internal Fighter Recruit(string name, Crew crew, string role, Rules r, Random dice)
        {
            var t = TypeOf(crew);
            IList<string> first = t?.First ?? (IList<string>)First, last = t?.Last ?? (IList<string>)Last;
            var called = "";
            for (var i = 0; i < 20 && (i == 0 || crew.Fighters.Any(x => x.Name == called)); i++) called = first[dice.Next(first.Count)] + " " + last[dice.Next(last.Count)];
            return new Fighter
            {
                // the plugin finds fighters by gang_<crew>_<number>
                Id = $"gang_{name}_{crew.Fighters.Count + 1:00}", Name = called, Role = role,
                Unit = role == "leader" ? "unit_imp_commander_default" : role == "champion" ? "unit_imp_veteran_default" : "unit_imp_guardsman_lasgun_default",
                BaseHealth = Math.Round((role == "leader" ? r.LeaderHealth : role == "champion" ? r.ChampionHealth : r.HireHealth) * (t?.Health ?? 1)),
                BaseDamage = t?.Damage ?? 1, BaseSpeed = t?.Speed ?? 1
            };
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

        public const string Player = "crew";

        public static List<GangType> Gangs(string path) => JsonSerializer.Deserialize<List<GangType>>(File.ReadAllText(path), Json);

        public static Campaign Load(string path, List<GangType> gangs)
        {
            var c = Load(path);
            c.Types = gangs.ToDictionary(g => g.Id);
            return c;
        }

        /// <summary>A new campaign: the player's gang against the others of gangs.json.</summary>
        public static Campaign Found(List<GangType> gangs, string mine, int seed, Rules r)
        {
            if (gangs.All(g => g.Id != mine)) throw new InvalidDataException("no gang " + mine);
            var c = new Campaign { Seed = seed, Types = gangs.ToDictionary(g => g.Id) };
            var dice = c.Dice(7);
            foreach (var g in gangs.OrderByDescending(g => g.Id == mine))
            {
                var key = g.Id == mine ? Player : g.Id;
                var crew = c.Crews[key] = new Crew { Money = r.StartMoney, Turf = 3, Gang = g.Id, Name = g.Name };
                for (var i = 0; i < r.StartCrew; i++)
                {
                    var f = c.Recruit(key, crew, i == 0 ? "leader" : i < 3 ? "champion" : "ganger", r, dice);
                    if (f.Role == "ganger") f.Loadout["weapon"] = i < 5 ? g.Weapon : "rifle";
                    crew.Fighters.Add(f);
                }
            }

            return c;
        }

        /// <summary>The roster of the next fight for the plugin. The ticket comes back in result.json.</summary>
        public static string Prepare(Campaign c, string opponent, Rules r)
        {
            if (opponent == Player || !c.Crews.ContainsKey(opponent)) throw new InvalidDataException("no opponent " + opponent);
            if (c.Pick(Player, r).Count == 0 || c.Pick(opponent, r).Count == 0) throw new InvalidDataException("nobody is fit to fight");
            c.Opponent = opponent;
            object Side(string k) => new
            {
                name = c.Crews[k].Name, plate = c.TypeOf(c.Crews[k]).Plate, cloth = c.TypeOf(c.Crews[k]).Cloth,
                fighters = c.Pick(k, r).Select(f => new { id = f.Id, name = f.Name, unit = f.Body(r), health = Math.Round(f.Health(r)), damage = Math.Round(f.Damage(r), 2), speed = Math.Round(f.Speed(r), 2) }).ToArray()
            };
            return JsonSerializer.Serialize(new { ticket = c.Ticket, crews = new { crew = Side(Player), rivals = Side(opponent) } }, Json);
        }

        /// <summary>Takes over a fight from the game: checks the ticket, keeps the old save, settles, saves.</summary>
        public static List<string> Apply(string save, string result, List<GangType> gangs, Rules r)
        {
            var c = Load(save, gangs);
            using (var d = JsonDocument.Parse(File.ReadAllText(result)))
            {
                var t = d.RootElement.TryGetProperty("ticket", out var e) ? e.GetString() : null;
                if (c.Opponent == null || t != c.Ticket) throw new InvalidDataException("this result is not from the fight this campaign is waiting for");
            }

            File.Copy(save, $"{save}.turn{c.Turn:000}", true);
            foreach (var old in Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(save)), Path.GetFileName(save) + ".turn*").OrderByDescending(x => x, StringComparer.Ordinal).Skip(5)) File.Delete(old);
            var log = c.EndTurn(Result(result), r, Player);
            Save(c, save);
            return log;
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
                string id = f.GetProperty("id").GetString(), crew = id.Split('_')[1]; // the campaign's name for the crew, not the side it stood on
                var fell = f.GetProperty("fell").GetBoolean();
                o.Fought.Add(id);
                if (fell) o.Fell.Add(id);
                if (fell && f.TryGetProperty("killer", out var k) && k.ValueKind == JsonValueKind.String) o.Kills[k.GetString()] = (o.Kills.TryGetValue(k.GetString(), out var had) ? had : 0) + 1;
                left[crew] = (left.TryGetValue(crew, out var n) ? n : 0) + (fell ? 0 : 1);
            }

            var up = left.Where(x => x.Value > 0).ToList();
            if (up.Count == 1 && left.Count > 1) o.Winner = up[0].Key;
            return o;
        }
    }
}
