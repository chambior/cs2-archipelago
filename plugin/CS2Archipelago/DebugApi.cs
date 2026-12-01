using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace CS2Archipelago;

/// Cheat interface for development (brief 3, step 4): POST /cmd {"cmd": ..., ...}, header
/// "Authorization: Bearer <token>". Off by default; enabled by the server-side config only.
///   state                       items, locations, connection
///   give {item}                 apply an item as if received (local only, nothing sent)
///   take {item}                 remove one copy
///   check {location}            complete a location (sent to the room)
///   money {amount}              set the stored money
internal sealed class DebugApi(ApPlugin plugin, DebugApiConfig cfg)
{
    private readonly HttpListener _listener = new();
    private readonly byte[] _token = Encoding.UTF8.GetBytes(cfg.Token);

    public void Start()
    {
        _listener.Prefixes.Add($"http://{cfg.Bind}:{cfg.Port}/");
        _listener.Start();
        _ = Task.Run(Loop);
        plugin.Log($"debug API on http://{cfg.Bind}:{cfg.Port}/");
    }

    public void Stop() { try { _listener.Stop(); _listener.Close(); } catch { } }

    private async Task Loop()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); } catch { break; }
            _ = Task.Run(() => Handle(ctx));
        }
    }

    private async Task Handle(HttpListenerContext ctx)
    {
        JsonObject res;
        var code = 200;
        try
        {
            var h = ctx.Request.Headers["Authorization"] ?? "";
            if (!h.StartsWith("Bearer ") || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(h[7..].Trim()), _token))
            { code = 401; res = new JsonObject { ["ok"] = false, ["error"] = "unauthorized" }; }
            else
            {
                using var r = new StreamReader(ctx.Request.InputStream);
                var a = JsonNode.Parse(await r.ReadToEndAsync())!.AsObject();
                res = await Server.NextFrameAsync(() => Run(a));
                res["ok"] = true;
            }
        }
        catch (Exception e) { code = 400; res = new JsonObject { ["ok"] = false, ["error"] = e.Message }; }
        var bytes = Encoding.UTF8.GetBytes(res.ToJsonString());
        ctx.Response.StatusCode = code;
        ctx.Response.ContentType = "application/json";
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }

    private JsonObject Run(JsonObject a)
    {
        string Arg(string k) => a[k]?.ToString() ?? throw new Exception($"missing \"{k}\"");
        var s = plugin.State;
        switch (Arg("cmd"))
        {
            case "state":
                return new JsonObject
                {
                    ["ap"] = plugin.Ap.StatusLine(), ["money"] = s.Money, ["item_index"] = s.ItemIndex,
                    ["items"] = new JsonArray(s.Items.Select(i => (JsonNode)i).ToArray()),
                    ["checked"] = new JsonArray(s.Checked.Select(i => (JsonNode)i).ToArray()),
                    ["scenario"] = s.CurrentScenario, ["live"] = plugin.ScenarioLive,
                    ["players"] = new JsonArray(Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false }).Select(p => (JsonNode)new JsonObject
                    {
                        ["name"] = p.PlayerName, ["team"] = p.TeamNum, ["alive"] = p.PawnIsAlive,
                        ["weapons"] = new JsonArray((p.PlayerPawn.Value?.WeaponServices?.MyWeapons.Select(h => h.Value is { IsValid: true } w ? $"{w.DesignerName}#{w.AttributeManager.Item.ItemDefinitionIndex}" : null) ?? []).Where(n => n != null).Select(n => (JsonNode)n!).ToArray()),
                    }).ToArray()),
                };
            case "give":
                s.Items.Add(Arg("item")); s.Save(); plugin.UpdateProhibited();
                plugin.Announce($"[debug] reçu {Arg("item")}");
                return new JsonObject { ["count"] = s.Count(Arg("item")) };
            case "effect":          // a filler / trap effect on a player by name (a bot: tests without chambior)
            {
                var who = Arg("player");
                var p = Utilities.GetPlayers().FirstOrDefault(x => x is { IsValid: true } && x.PlayerName.Equals(who, StringComparison.OrdinalIgnoreCase))
                        ?? throw new Exception($"no player {who}");
                plugin.ApplyEffect(p, Arg("item"));
                return new JsonObject { ["player"] = p.PlayerName, ["alive"] = p.PawnIsAlive };
            }
            case "entities":        // how many entities of a designer name (tests)
            {
                var name = Arg("name");
                var n = Utilities.GetAllEntities().Count(e => e.DesignerName == name);
                return new JsonObject { ["name"] = name, ["count"] = n };
            }
            case "spawnat":         // creates an entity by designer name at a player's feet, DispatchSpawn, optional input (tests)
            {
                var who = Arg("player");
                var p = Utilities.GetPlayers().First(x => x.PlayerName.Equals(who, StringComparison.OrdinalIgnoreCase));
                var o = p.PlayerPawn.Value!.AbsOrigin!;
                var ent = Utilities.CreateEntityByName<CBaseEntity>(Arg("name")) ?? throw new Exception("not created");
                ent.Teleport(new CounterStrikeSharp.API.Modules.Utils.Vector(o.X, o.Y, o.Z + 2), new CounterStrikeSharp.API.Modules.Utils.QAngle(0, 0, 0), new CounterStrikeSharp.API.Modules.Utils.Vector(0, 0, 0));
                ent.TeamNum = (byte)(p.TeamNum == 2 ? 3 : 2);
                ent.DispatchSpawn();
                if (a["input"]?.ToString() is { Length: > 0 } inp) ent.AcceptInput(inp);
                return new JsonObject { ["index"] = ent.Index };
            }
            case "reset":           // progress, money and arsenal back to the start (before a real game)
                plugin.ResetState();
                return new JsonObject { ["items"] = plugin.State.Items.Count };
            case "retakespots":     // the Retake site and spots of the current map (tests)
                return plugin.RetakeSpotsInfo();
            case "stand_in":        // tests without the player: a bot counts as him, a scenario is "live"
            {
                var who = a["player"]?.ToString();
                if (string.IsNullOrEmpty(who)) { plugin.StandIn = -1; plugin.ScenarioLive = false; return new JsonObject { ["stand_in"] = null }; }
                var p = Utilities.GetPlayers().First(x => x.PlayerName.Equals(who, StringComparison.OrdinalIgnoreCase));
                plugin.StandIn = p.Slot;
                s.CurrentScenario = a["scenario"]?.ToString() ?? "Classic";
                plugin.ScenarioLive = true;
                if (a["start"]?.GetValue<bool>() == true) { plugin.ScenarioLive = false; plugin.StartScenario(); }
                return new JsonObject { ["stand_in"] = p.PlayerName, ["slot"] = p.Slot, ["scenario"] = s.CurrentScenario };
            }
            case "hp":              // a player's health (tests)
            {
                var who = Arg("player");
                var p = Utilities.GetPlayers().First(x => x.PlayerName.Equals(who, StringComparison.OrdinalIgnoreCase));
                if (p.PlayerPawn.Value is { } pw) { pw.Health = int.Parse(Arg("value")); Utilities.SetStateChanged(pw, "CBaseEntity", "m_iHealth"); }
                return new JsonObject { ["player"] = p.PlayerName, ["alive"] = p.PawnIsAlive };
            }
            case "fakekill":        // fires a player_death event with the given flags (tests of the achievements)
            {
                CCSPlayerController Who(string n) => Utilities.GetPlayers().First(x => x.PlayerName.Equals(n, StringComparison.OrdinalIgnoreCase));
                bool B(string k) => a[k]?.GetValue<bool>() ?? false;
                if (!Who(Arg("victim")).PawnIsAlive || !Who(Arg("attacker")).PawnIsAlive) throw new Exception("living players only");
                var ev = new EventPlayerDeath(true)
                {
                    Userid = Who(Arg("victim")), Attacker = Who(Arg("attacker")), Weapon = a["weapon"]?.ToString() ?? "ak47",
                    Headshot = B("headshot"), Penetrated = B("penetrated") ? 1 : 0, Attackerinair = B("inair"), Noscope = B("noscope"),
                    Thrusmoke = B("smoke"), Attackerblind = B("blind"),
                };
                // only on living players, one at a time: a fake kill of a dead player crashed the server (tests of
                // 2026-12-01), so did a fake bomb_defused (the game handles it too): never on a server with players
                ev.FireEvent(false);
                return new JsonObject { ["fired"] = 1 };
            }
            case "fakekill2":       // two kills in the same frame on two different living players (Ammo Conservation)
            {
                CCSPlayerController Who(string n) => Utilities.GetPlayers().First(x => x.PlayerName.Equals(n, StringComparison.OrdinalIgnoreCase));
                var att = Who(Arg("attacker"));
                var victims = a["victims"]!.AsArray().Select(v => Who(v!.ToString())).ToList();
                if (victims.Count != 2 || victims.Any(v => !v.PawnIsAlive) || victims[0].Slot == victims[1].Slot || !att.PawnIsAlive)
                    throw new Exception("two different living victims and a living attacker");
                foreach (var v in victims) new EventPlayerDeath(true) { Userid = v, Attacker = att, Weapon = a["weapon"]?.ToString() ?? "awp" }.FireEvent(false);
                return new JsonObject { ["fired"] = 2 };
            }
            case "c4":              // the planted bomb: blow it this many seconds after the defuse in progress ends (tests)
            {
                var c4 = Utilities.FindAllEntitiesByDesignerName<CPlantedC4>("planted_c4").FirstOrDefault() ?? throw new Exception("no planted bomb");
                var defuser = c4.BombDefuser.Value?.Controller.Value?.As<CCSPlayerController>();
                if (a["after_defuse"] is { } d)
                {
                    if (!c4.BeingDefused) throw new Exception("nobody is defusing");
                    if (a["stand_in_defuser"]?.GetValue<bool>() == true && defuser != null) plugin.StandIn = defuser.Slot;
                    c4.C4Blow = c4.DefuseCountDown + (float)d.GetValue<double>();
                    Utilities.SetStateChanged(c4, "CPlantedC4", "m_flC4Blow");
                }
                return new JsonObject { ["defuser"] = defuser?.PlayerName, ["defusing"] = c4.BeingDefused, ["blow_in"] = c4.C4Blow - Server.CurrentTime, ["defused_in"] = c4.DefuseCountDown - Server.CurrentTime };
            }
            case "fakeevent":       // bomb and pickup events by a player (tests of the achievements)
            {
                var p = Utilities.GetPlayers().First(x => x.PlayerName.Equals(Arg("player"), StringComparison.OrdinalIgnoreCase));
                switch (Arg("event"))
                {
                    case "bomb_planted": new EventBombPlanted(true) { Userid = p }.FireEvent(false); break;
                    case "bomb_begindefuse": new EventBombBegindefuse(true) { Userid = p }.FireEvent(false); break;
                    case "bomb_abortdefuse": new EventBombAbortdefuse(true) { Userid = p }.FireEvent(false); break;
                    case "item_pickup": new EventItemPickup(true) { Userid = p, Item = Arg("item") }.FireEvent(false); break;
                    default: throw new Exception("unknown event");
                }
                return new JsonObject { ["fired"] = Arg("event") };
            }
            case "pawn":            // a player's active weapon clip, move type, money, defusing (tests)
            {
                var p = Utilities.GetPlayers().First(x => x.PlayerName.Equals(Arg("player"), StringComparison.OrdinalIgnoreCase));
                var pw = p.PlayerPawn.Value ?? throw new Exception("no pawn");
                if (a["clip"] is { } c && pw.WeaponServices?.ActiveWeapon.Value is { } w) { w.Clip1 = (int)c.GetValue<double>(); Utilities.SetStateChanged(w, "CBasePlayerWeapon", "m_iClip1"); }
                if (a["ladder"]?.GetValue<bool>() == true) pw.ActualMoveType = MoveType_t.MOVETYPE_LADDER;
                if (a["ladder"]?.GetValue<bool>() == false) pw.ActualMoveType = MoveType_t.MOVETYPE_WALK;
                if (a["defusing"] is { } d) pw.IsDefusing = d.GetValue<bool>();
                if (a["money"] is { } m && p.InGameMoneyServices is { } ms) { ms.Account = (int)m.GetValue<double>(); Utilities.SetStateChanged(p, "CCSPlayerController", "m_pInGameMoneyServices"); }
                return new JsonObject { ["player"] = p.PlayerName, ["active"] = pw.WeaponServices?.ActiveWeapon.Value?.DesignerName };
            }
            case "uncheck":         // forget a location locally (the room keeps it done): to try it again (tests)
                s.Checked.Remove(Arg("location")); s.Save();
                return new JsonObject { ["checked"] = s.Checked.Count };
            case "streak":          // rounds survived in a row (to give back a streak a reload lost)
                s.RoundsAlive = int.Parse(Arg("value")); s.Save();
                return new JsonObject { ["streak"] = s.RoundsAlive };
            case "takeweapon":      // takes a weapon from the human player (test of TakeWeapon)
                foreach (var p in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false })) plugin.TakeWeapon(p, Arg("weapon"));
                return new JsonObject();
            case "take":
                s.Items.Remove(Arg("item")); s.Save(); plugin.UpdateProhibited();
                return new JsonObject { ["count"] = s.Count(Arg("item")) };
            case "check":
                plugin.Ap.Check(Arg("location"));
                return new JsonObject { ["sent"] = plugin.Ap.LocationId(Arg("location")) > 0 };
            case "money":
                s.Money = int.Parse(Arg("amount")); s.Save();
                foreach (var p in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false })) plugin.SetMoneyOf(p, s.Money);
                return new JsonObject { ["money"] = s.Money };
            case "round":
                plugin.ForceRound(Arg("result") == "win");
                return new JsonObject { ["round"] = Arg("result") };
            case "wstest":
            {
                // raw websocket from the game process, to tell the network from the client library
                var url = Arg("url");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    using var ws = new System.Net.WebSockets.ClientWebSocket();
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    ws.ConnectAsync(new Uri(url), cts.Token).GetAwaiter().GetResult();
                    return new JsonObject { ["state"] = ws.State.ToString(), ["ms"] = sw.ElapsedMilliseconds };
                }
                catch (Exception e)
                {
                    var chain = new List<string>();
                    for (var x = e; x != null; x = x.InnerException) chain.Add($"{x.GetType().Name}: {x.Message}");
                    return new JsonObject { ["error"] = string.Join(" <- ", chain), ["ms"] = sw.ElapsedMilliseconds };
                }
            }
            default:
                throw new Exception("unknown command (state, give, take, check, money, round, wstest)");
        }
    }
}
