using System.Reflection;
using System.Text.Json.Nodes;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Achievements D (jumps, positions) and E (pro clips): zones recorded in game with Cs2DevTools
/// (data/maps/*.json, embedded in the plugin). One location per zone of kind jump_end, pro_clip or
/// achievement, named "<Map> - <zone>" (tools/gen_map_achievements.py, same list as the apworld).
public partial class ApPlugin
{
    /// A convex floor polygon between two heights; a player is in it when his feet are.
    private sealed record MapZone(string Name, string Kind, float[][] Corners, float ZMin, float ZMax, JsonObject Raw)
    {
        public bool Contains(Vector? v)
        {
            if (v == null || v.Z < ZMin || v.Z > ZMax) return false;
            var sign = 0;
            for (var i = 0; i < Corners.Length; i++)
            {
                var a = Corners[i];
                var b = Corners[(i + 1) % Corners.Length];
                var s = Math.Sign((b[0] - a[0]) * (v.Y - a[1]) - (b[1] - a[1]) * (v.X - a[0]));
                if (s == 0) continue;
                if (sign == 0) sign = s;
                else if (s != sign) return false;
            }
            return true;
        }

        public JsonObject Cond => Raw["condition"] as JsonObject ?? new JsonObject();
        public string? Side => Raw["side"]?.ToString();
        public double? Limit => Raw["limit"]?.GetValue<double>();
    }

    private static readonly HashSet<string> AchievementKinds = ["jump_end", "pro_clip", "achievement"];
    private Dictionary<string, MapZone> _zones = new();
    private string _zonesMap = "";
    private float _roundLiveAt = -1;           // Server.CurrentTime of the freeze end, -1 before it
    private int _tick;

    private static float[] F(JsonNode n) => n.AsArray().Select(x => (float)x!.GetValue<double>()).ToArray();

    private void LoadZones()
    {
        _zonesMap = Server.MapName;
        _zones = new();
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"maps.{Server.MapName}.json");
        if (s == null) return;
        var root = JsonNode.Parse(s)!;
        if (root["zones"] is not JsonObject zones) return;
        foreach (var (name, node) in zones)
        {
            if (node is not JsonObject z) continue;
            var kind = z["kind"]?.ToString() ?? "";
            if (z["corners"] is JsonArray cs)
            {
                var zz = F(z["z"]!);
                _zones[name] = new MapZone(name, kind, cs.Select(c => F(c!)).ToArray(), zz[0], zz[1], z);
            }
            else if (z["min"] is { } mn && z["max"] is { } mx)
            {
                var a = F(mn); var b = F(mx);
                _zones[name] = new MapZone(name, kind, [[a[0], a[1]], [b[0], a[1]], [b[0], b[1]], [a[0], b[1]]], a[2], b[2], z);
            }
        }
        Log($"{_zones.Count(z => AchievementKinds.Contains(z.Value.Kind))} map achievements on {Server.MapName}");
    }

    private string ZoneLocation(MapZone z) => $"{MapItemName} - {z.Name}";
    private bool Done(MapZone z) => State.Checked.Contains(ZoneLocation(z));

    private static bool SideOk(MapZone z, CCSPlayerController p) => z.Side switch
    {
        "t" => p.TeamNum == (byte)CsTeam.Terrorist,
        "ct" => p.TeamNum == (byte)CsTeam.CounterTerrorist,
        _ => true,
    };

    /// Seconds since the round went live (freeze end), or null during the freeze time.
    private float? SinceLive => _roundLiveAt < 0 ? null : Server.CurrentTime - _roundLiveAt;

    private static Vector? Feet(CCSPlayerController? p) => p?.PlayerPawn.Value?.AbsOrigin;

    /// Kills of the round per attacker slot, for multi-kill clips: (weapon, attacker in zone, hp)
    private readonly Dictionary<int, List<(string Weapon, bool InZone)>> _clipKills = new();
    // defuse in progress by a human: in the zone, hurt by fire meanwhile
    private (int Slot, bool Burnt)? _defusing;

    private void RegisterMapAchievements()
    {
        RegisterListener<Listeners.OnMapStart>(_ => { _zonesMap = ""; _roundLiveAt = -1; });
        RegisterEventHandler<EventRoundStart>((_, _) => { _roundLiveAt = -1; _clipKills.Clear(); _defusing = null; return HookResult.Continue; });
        RegisterEventHandler<EventRoundFreezeEnd>((_, _) => { _roundLiveAt = Server.CurrentTime; return HookResult.Continue; });

        // D: reaching a zone (8 times a second)
        RegisterListener<Listeners.OnTick>(() =>
        {
            if (++_tick % 8 != 0) return;
            if (_zonesMap != Server.MapName) LoadZones();
            if (_zones.Count == 0) return;
            foreach (var p in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false, PawnIsAlive: true }))
            {
                var feet = Feet(p);
                foreach (var z in _zones.Values.Where(z => z.Kind == "jump_end" && !Done(z)))
                {
                    if (!SideOk(z, p) || !z.Contains(feet)) continue;
                    if (z.Limit is { } lim && (SinceLive is not { } t || t > lim)) continue;
                    Ap.Check(ZoneLocation(z));
                }
            }
        });

        // E: kills and deaths
        RegisterEventHandler<EventPlayerDeath>((e, _) =>
        {
            if (_zones.Count == 0) return HookResult.Continue;
            var victim = e.Userid;
            var attacker = e.Attacker;
            var weapon = "weapon_" + e.Weapon;          // "inferno" -> "weapon_inferno"
            // 1g: dying in the zone of one's own molotov
            if (victim is { IsValid: true, IsBot: false })
                foreach (var z in Clips().Where(z => z.Cond["die_in_zone"] != null))
                {
                    var self = z.Cond["killed_by"]?.ToString() != "self" || attacker == null || attacker.Slot == victim.Slot;
                    if (self && WeaponOk(z, weapon) && z.Contains(Feet(victim))) Ap.Check(ZoneLocation(z));
                }
            if (attacker is not { IsValid: true, IsBot: false } || victim is not { IsValid: true } || attacker.Slot == victim.Slot
                || attacker.TeamNum == victim.TeamNum) return HookResult.Continue;
            var at = Feet(attacker);
            var hp = attacker.PlayerPawn.Value?.Health ?? 0;
            foreach (var z in Clips().Where(z => z.Cond["kills"] != null))
            {
                var c = z.Cond;
                if (!SideOk(z, attacker) || !WeaponOk(z, weapon)) continue;
                var inZone = c["player_in_zone"] == null && c["in_zone"] == null || z.Contains(at);
                if (c["noscope"] != null && !e.Noscope) continue;
                if (c["attacker_in_air"] != null && !e.Attackerinair) continue;
                if (c["penetrated"] != null && e.Penetrated <= 0) continue;
                if (c["within_s_of_round_live"] is { } w && (SinceLive is not { } t || t > w.GetValue<double>())) continue;
                if (c["victim_in_zone"]?.ToString() is { } vz && !(_zones.TryGetValue(vz, out var target) && target.Contains(Feet(victim)))) continue;
                var kills = c["kills"]!.GetValue<int>();
                if (kills <= 1) { if (inZone) Ap.Check(ZoneLocation(z)); continue; }
                // several kills in the round (ZywOo): all from the zone, or only the last one with low hp
                var list = _clipKills.TryGetValue(attacker.Slot, out var l) ? l : _clipKills[attacker.Slot] = new();
                list.Add((z.Name, z.Contains(at)));
                var mine = list.Where(k => k.Weapon == z.Name).ToList();
                if (mine.Count < kills) continue;
                var all = mine.All(k => k.InZone);
                var lastLow = c["or"] is JsonObject or && mine[^1].InZone
                    && or["player_hp_below"] is { } hb && hp < hb.GetValue<int>();
                if (all || lastLow) Ap.Check(ZoneLocation(z));
            }
            return HookResult.Continue;
        });

        // olofmeister: a defuse from the zone while burning
        RegisterEventHandler<EventBombBegindefuse>((e, _) =>
        {
            if (e.Userid is { IsValid: true, IsBot: false } p && Clips().Any(z => z.Cond["defuse"] != null && z.Contains(Feet(p))))
                _defusing = (p.Slot, false);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventBombAbortdefuse>((_, _) => { _defusing = null; return HookResult.Continue; });
        RegisterEventHandler<EventPlayerHurt>((e, _) =>
        {
            if (_defusing is { } d && e.Userid is { IsValid: true } p && p.Slot == d.Slot && e.Weapon == "inferno")
                _defusing = (d.Slot, true);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventBombDefused>((e, _) =>
        {
            if (_defusing is { Burnt: true } d && e.Userid is { IsValid: true } p && p.Slot == d.Slot)
                foreach (var z in Clips().Where(z => z.Cond["defuse"] != null && z.Contains(Feet(p))))
                    Ap.Check(ZoneLocation(z));
            _defusing = null;
            return HookResult.Continue;
        });
    }

    private IEnumerable<MapZone> Clips() => _zones.Values.Where(z => z.Kind is "pro_clip" or "achievement" && !Done(z));

    private static bool WeaponOk(MapZone z, string weapon)
    {
        string N(string w) => Catalog.Normalize(w.StartsWith("weapon_") ? w : "weapon_" + w);
        var c = z.Cond;
        if (c["weapon"]?.ToString() is { } one && N(one) != N(weapon)) return false;
        if (c["weapons"] is JsonArray many && !many.Any(w => N(w!.ToString()) == N(weapon))) return false;
        return true;
    }
}
