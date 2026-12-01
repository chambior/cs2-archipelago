using System.Drawing;
using System.Text.Json.Nodes;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Markers on the ground for the map achievements (chambior, first real game): a frame of beams
/// around each zone not done yet and doable in the scenario being played (and on the player's side
/// when the zone wants one). Green while there is still time, red once the time limit is past.
public partial class ApPlugin
{
    private readonly Dictionary<string, (List<CBeam> Beams, bool Red)> _markers = new();

    /// Where an achievement can happen, as in the apworld (tools/gen_map_achievements.py requirement()).
    private static string Access(MapZone z)
    {
        var c = z.Cond;
        if (c["defuse"] != null) return "ct_defuse";
        if (z.Side != null || z.Limit != null || c["within_s_of_round_live"] != null) return "classic";
        if (c["kills"] != null || c["die_in_zone"] != null) return "play";
        return "map";
    }

    private bool AccessOk(MapZone z) => ScenarioLive && Access(z) switch
    {
        "classic" => State.CurrentScenario == "Classic",
        "ct_defuse" => State.CurrentScenario is "Classic" or "Retake",
        "play" => State.CurrentScenario is "Classic" or "Retake" or "Defense" or "Survival" or "Boss",
        _ => true,
    };

    /// The height of the frame: the zone's floor, or for a zone without one (pro clips), the lowest
    /// recorded point of that zone (points named after it).
    private float? FloorOf(MapZone z)
    {
        if (z.ZMin > -10000) return z.ZMin + 8;
        if (MapDoc(Server.MapName)?["points"] is not JsonObject pts) return null;
        var zs = pts.Where(kv => kv.Key.StartsWith(z.Name) && kv.Value?["pos"] is JsonArray).Select(kv => (float)kv.Value!["pos"]![2]!.GetValue<double>()).ToList();
        return zs.Count == 0 ? null : zs.Min() + 4;
    }

    private void ClearMarker(string name)
    {
        if (!_markers.Remove(name, out var m)) return;
        foreach (var b in m.Beams) if (b.IsValid) b.Remove();
    }

    private void ClearMarkers() { foreach (var n in _markers.Keys.ToList()) ClearMarker(n); }

    private void RefreshMarkers()
    {
        var me = Utilities.GetPlayers().FirstOrDefault(p => IsP(p));
        foreach (var z in _zones.Values.Where(z => AchievementKinds.Contains(z.Kind)))
        {
            if (me == null || Done(z) || !AccessOk(z) || !SideOk(z, me)) { ClearMarker(z.Name); continue; }
            var limit = z.Limit ?? z.Cond["within_s_of_round_live"]?.GetValue<double>();
            var red = limit is { } l && SinceLive is { } t && t > l;
            if (_markers.TryGetValue(z.Name, out var m) && m.Red == red && m.Beams.All(b => b.IsValid)) continue;
            ClearMarker(z.Name);
            if (FloorOf(z) is not { } h) continue;
            var color = red ? Color.FromArgb(255, 230, 40, 40) : Color.FromArgb(255, 40, 230, 80);
            var beams = new List<CBeam>();
            for (var i = 0; i < z.Corners.Length; i++)
            {
                var a = z.Corners[i];
                var b = z.Corners[(i + 1) % z.Corners.Length];
                var beam = Utilities.CreateEntityByName<CBeam>("beam");
                if (beam == null) continue;
                beam.Render = color;
                beam.Width = 2f;
                beam.Teleport(new Vector(a[0], a[1], h), new QAngle(0, 0, 0), new Vector(0, 0, 0));
                beam.EndPos.X = b[0];
                beam.EndPos.Y = b[1];
                beam.EndPos.Z = h;
                beam.DispatchSpawn();
                beams.Add(beam);
            }
            _markers[z.Name] = (beams, red);
        }
    }

    private void RegisterZoneMarkers(bool hotReload)
    {
        // the map change removes every entity: only forget them
        RegisterListener<Listeners.OnMapStart>(_ => _markers.Clear());
        AddTimer(1f, RefreshMarkers, CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);
        // beams left by the previous plugin instance (hot reload) are not ours any more
        // only on a hot reload: at the server start the entity system does not exist yet (the plugin
        // failed to load, 2026-12-01)
        if (hotReload) foreach (var b in Utilities.FindAllEntitiesByDesignerName<CBeam>("beam")) b.Remove();
    }
}
