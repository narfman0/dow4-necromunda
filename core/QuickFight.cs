using System;
using System.Collections.Generic;
using System.Linq;

namespace Gang.Core
{
    /// <summary>
    /// A stand-in for the game's fight: everybody shoots at somebody until one crew is gone. It knows no map, cover, movement
    /// or weapon ranges. Good for judging the campaign's numbers over many turns, not for judging a fight.
    /// </summary>
    public static class QuickFight
    {
        public static Outcome Run(Campaign c, Rules r, int salt = 2, string a = null, string b = null)
        {
            var dice = c.Dice(salt);
            var o = new Outcome();
            var sides = (a == null ? c.Crews.Keys.Take(2) : new[] { a, b }).Select(k => (name: k, men: c.Pick(k, r))).ToArray();
            var hp = new Dictionary<string, double>();
            foreach (var f in sides.SelectMany(s => s.men))
            {
                o.Fought.Add(f.Id);
                hp[f.Id] = f.Health(r);
            }

            for (var round = 0; round < 1000 && sides.All(s => s.men.Any(f => hp[f.Id] > 0)); round++)
            {
                // all shots of a round fall together, so nobody gains by being listed first
                var hits = new List<(Fighter by, Fighter at, double much)>();
                for (var s = 0; s < 2; s++)
                {
                    var targets = sides[1 - s].men.Where(f => hp[f.Id] > 0).ToList();
                    foreach (var f in sides[s].men.Where(f => hp[f.Id] > 0))
                        if (dice.NextDouble() < 0.35 * f.Speed(r)) hits.Add((f, targets[dice.Next(targets.Count)], (30 + 60 * dice.NextDouble()) * f.Damage(r)));
                }

                foreach (var (by, at, much) in hits)
                {
                    if (hp[at.Id] <= 0) continue;
                    hp[at.Id] -= much;
                    if (hp[at.Id] > 0) continue;
                    o.Fell.Add(at.Id);
                    o.Kills[by.Id] = (o.Kills.TryGetValue(by.Id, out var n) ? n : 0) + 1;
                }
            }

            var up = sides.Where(s => s.men.Any(f => hp[f.Id] > 0)).ToList();
            if (up.Count == 1) o.Winner = up[0].name;
            return o;
        }
    }
}
