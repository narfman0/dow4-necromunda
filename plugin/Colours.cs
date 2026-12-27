using System;
using System.Collections.Generic;
using System.Text.Json;
using KingArt.Entities.Components;
using UnityEngine;

namespace DoW4Gang
{
    /// <summary>
    /// Crew colours on the shipped soldiers: their own colour picture, read back from the running game, with the dull green
    /// plate and the tan cloth moved to the crew's two colours. Skin, metal, leather and lights keep theirs.
    /// </summary>
    internal static class Colours
    {
        static readonly Dictionary<string, (Color plate, Color cloth)> Crews = new Dictionary<string, (Color, Color)>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Material> Made = new Dictionary<string, Material>();
        static readonly Dictionary<int, (GameObject go, float until)> Waiting = new Dictionary<int, (GameObject, float)>();
        static readonly HashSet<IntPtr> Own = new HashSet<IntPtr>();
        static readonly Dictionary<int, List<(Renderer r, Material[] was)>> Dressed = new Dictionary<int, List<(Renderer, Material[])>>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static float _next;

        internal static void Set(string crew, JsonElement plate, JsonElement cloth)
        {
            Color C(JsonElement e) => new Color(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());
            Crews[crew] = (C(plate), C(cloth));
        }

        public static void Ready(KingArt.Dow.Pool.ModelInstance __instance)
        {
            try
            {
                if (__instance == null) return;
                var t = __instance.transform;
                if (t == null) return;
                var go = t.gameObject;
                // a body that comes back from the pool may belong to anybody now
                Undress(go.GetInstanceID());
                if (Fight.On) Waiting[go.GetInstanceID()] = (go, Time.realtimeSinceStartup + 20f);
            }
            catch
            {
            }
        }

        static void Undress(int id)
        {
            if (!Dressed.TryGetValue(id, out var l)) return;
            Dressed.Remove(id);
            foreach (var (r, was) in l)
                if (r != null) r.sharedMaterials = was;
        }

        public static void Tick()
        {
            if (Waiting.Count == 0 || Time.realtimeSinceStartup < _next) return;
            _next = Time.realtimeSinceStartup + 0.25f;
            foreach (var kv in new List<KeyValuePair<int, (GameObject go, float until)>>(Waiting))
            {
                try
                {
                    if (kv.Value.go == null || Time.realtimeSinceStartup > kv.Value.until || Dress(kv.Key, kv.Value.go)) Waiting.Remove(kv.Key);
                }
                catch (Exception e)
                {
                    Waiting.Remove(kv.Key);
                    if (Said.Add(e.Message)) Plugin.Note("colours: " + e);
                }
            }
        }

        /// <summary>True when there is nothing more to do for this body.</summary>
        static bool Dress(int id, GameObject go)
        {
            var info = go.GetComponent<EntityInfoComponent>();
            if (info == null) return true;
            var key = Fight.Key(info.Identifier);
            if (key == null) return !string.IsNullOrEmpty(info.Identifier) && info.EntityId > 0;
            if (!Fight.All.TryGetValue(key, out var x) || !Crews.TryGetValue(x.Crew, out var crew)) return true;
            var l = new List<(Renderer, Material[])>();
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;
                var now = new Material[mats.Length];
                var any = false;
                for (var i = 0; i < mats.Length; i++)
                {
                    now[i] = mats[i];
                    if (mats[i] == null || Own.Contains(mats[i].Pointer) || !mats[i].HasProperty("_BaseColorMap")) continue;
                    var pic = mats[i].GetTexture("_BaseColorMap");
                    if (pic == null || pic.width < 256) continue;
                    var name = x.Crew + "|" + mats[i].GetInstanceID();
                    if (!Made.TryGetValue(name, out var m) || m == null)
                    {
                        m = new Material(mats[i]) { hideFlags = HideFlags.DontUnloadUnusedAsset };
                        m.SetTexture("_BaseColorMap", Paint(pic, crew.plate, crew.cloth, x.Crew));
                        Made[name] = m;
                        Own.Add(m.Pointer);
                    }

                    now[i] = m;
                    any = true;
                }

                if (!any) continue;
                l.Add((r, mats));
                r.sharedMaterials = now;
            }

            if (l.Count == 0) return false; // the renderers come a little after the body
            Dressed[id] = l;
            if (Said.Add(key)) Plugin.Note($"colours: {x.Name} dressed, {l.Count} renderers");
            return true;
        }

        static Texture2D Paint(Texture t, Color plate, Color cloth, string crew)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Graphics.Blit(t, rt);
            RenderTexture.active = rt;
            var o = new Texture2D(t.width, t.height, TextureFormat.RGBA32, true) { hideFlags = HideFlags.DontUnloadUnusedAsset, name = "gang_" + crew + "_" + t.name };
            o.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var px = o.GetPixels32();
            var n = px.Length;
            var c = new Color32[n];
            int plates = 0, cloths = 0;
            for (var i = 0; i < n; i++)
            {
                c[i] = Recolour.One(px[i], plate, cloth, out var kind);
                if (kind == 1) plates++;
                else if (kind == 2) cloths++;
            }

            o.SetPixels32(c);
            o.Apply(true);
            Plugin.Note($"colours: {t.name} {t.width} x {t.height} for {crew}: {100f * plates / n:0} % plate, {100f * cloths / n:0} % cloth, {clock.ElapsedMilliseconds} ms");
            return o;
        }
    }

    internal static class Recolour
    {
        /// <summary>Same rule as tools/recolour_check.py, which shows it on the exported pictures: change both together.</summary>
        internal static Color32 One(Color32 p, Color plate, Color cloth, out int kind)
        {
            kind = 0;
            float r = p.r / 255f, g = p.g / 255f, b = p.b / 255f;
            float hi = Math.Max(r, Math.Max(g, b)), lo = Math.Min(r, Math.Min(g, b)), d = hi - lo;
            if (hi < 0.04f || d < 0.004f) return p;
            var s = d / hi;
            var h = hi == r ? 60f * (g - b) / d : hi == g ? 60f * (b - r) / d + 120f : 60f * (r - g) / d + 240f;
            if (h < 0f) h += 360f;
            float Ramp(float v, float a, float z) => Math.Min(1f, Math.Max(0f, (v - a) / (z - a)));
            var green = Ramp(h, 65f, 85f) * Ramp(h, 185f, 170f) * Ramp(s, 0.05f, 0.12f) * Ramp(s, 0.75f, 0.6f);
            var tan = Ramp(h, 20f, 25f) * Ramp(h, 60f, 50f) * Ramp(s, 0.10f, 0.16f) * Ramp(s, 0.5f, 0.42f) * Ramp(hi, 0.25f, 0.36f);
            var w = Math.Max(green, tan);
            if (w <= 0f) return p;
            kind = green >= tan ? 1 : 2;
            var to = kind == 1 ? plate : cloth;
            // the picture's own light and wear stay: brightness against the usual brightness of that material
            var light = (0.3f * r + 0.59f * g + 0.11f * b) / (kind == 1 ? 0.34f : 0.50f);
            byte Mix(float was, float want) => (byte)Math.Round(255f * Math.Min(1f, Math.Max(0f, was + (want * light - was) * w)));
            return new Color32(Mix(r, to.r), Mix(g, to.g), Mix(b, to.b), p.a);
        }
    }
}
