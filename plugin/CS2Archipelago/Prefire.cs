using System.Reflection;
using System.Text.Json.Nodes;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Entities.Constants;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Prefire (brief 4.4, flow decided with chambior on the cs2-devtools prototype, NOTES.md):
/// a best-of (YAML best_of, BO3 by default) of attempts. Each attempt is a round: the player (T)
/// starts at pf_start with 5 s of freeze time to buy anywhere, the CT bots stand frozen on the
/// pf_NN points with a PP-Bizon and kevlar; every bot dead = attempt won, the player dead = lost.
/// The bots' own AI aims and shoots; every 5 s a bot that sees the player is turned toward him.
public partial class ApPlugin
{
    private const string PrefireWeapon = "weapon_bizon";
    private List<(float[] Pos, float[] Ang)> _pfPoints = new();
    private (float[] Pos, float[] Ang)? _pfStart;
    private readonly Dictionary<int, int> _pfAssigned = new();      // bot slot -> point index
    // per point, this round: free, held by a living bot, or its bot is dead (never refilled)
    private enum PfPoint { Free, Held, Dead }
    private PfPoint[] _pfState = [];
    private int _boWon, _boLost;
    private bool _attemptOver;
    private CounterStrikeSharp.API.Modules.Timers.Timer? _pfFaceTimer;

    private bool PrefireLive => ScenarioLive && State.CurrentScenario == "Prefire";
    private int RoundsToWin => (int)SlotInt("best_of", 3) / 2 + 1;

    private static JsonNode? MapDoc(string map)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"maps.{map}.json");
        return s == null ? null : JsonNode.Parse(s);
    }

    private bool LoadPrefire()
    {
        _pfPoints = new();
        _pfStart = null;
        _pfAssigned.Clear();
        _pfState = [];
        if (MapDoc(Server.MapName)?["points"] is not JsonObject pts) return false;
        foreach (var (name, p) in pts.OrderBy(kv => kv.Key))
        {
            if (p?["pos"] is null || p["ang"] is null) continue;
            var kind = p["kind"]?.ToString();
            if (kind == "prefire_bot") _pfPoints.Add((F(p["pos"]!), F(p["ang"]!)));
            else if (kind == "prefire_start") _pfStart = (F(p["pos"]!), F(p["ang"]!));
        }
        _pfState = new PfPoint[_pfPoints.Count];
        return _pfStart != null && _pfPoints.Count > 0;
    }

    private void StartPrefire(bool resume = false)
    {
        if (!LoadPrefire()) { Announce($"pas de parcours prefire enregistré sur {MapItemName}"); return; }
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
        if (me == null) return;
        if (!resume) { _boWon = 0; _boLost = 0; }
        if (me.TeamNum != (byte)CsTeam.Terrorist) me.ChangeTeam(CsTeam.Terrorist);
        Server.ExecuteCommand(string.Join("; ",
            "sv_cheats 0", "mp_ignore_round_win_conditions 1", "mp_respawn_on_death_t 0", "mp_respawn_on_death_ct 0",
            "mp_freezetime 5", "mp_buy_anywhere 1", "mp_buytime 9999", "mp_roundtime 60", "mp_roundtime_defuse 60",
            "mp_give_player_c4 0", "mp_maxrounds 99", "mp_halftime 0", "mp_match_can_clinch 0", "mp_warmuptime 0",
            "mp_limitteams 0", "mp_autoteambalance 0", "sv_infinite_ammo 0", "mp_round_restart_delay 3",
            "bot_stop 0", "bot_dont_shoot 0", "bot_difficulty 3", "bot_defer_to_human_items 1"));
        NoTeamDamageKick();
        ApplyEconomyCvars();
        ScenarioLive = true;
        if (resume) return;
        // at most 10 bots (10 players per team, and over that the quota manager kicks and re-adds bots
        // all the time): a bot that dies comes back on the next point of the course, until every
        // point has been cleared
        Server.ExecuteCommand($"bot_kick; bot_quota_mode normal; bot_join_team ct; bot_quota {Math.Min(10, _pfPoints.Count)}");
        _pfFaceTimer?.Kill();
        _pfFaceTimer = AddTimer(5f, FaceSeenPlayers, CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);
        Announce($"Prefire sur {MapItemName} : {_pfPoints.Count} bots, BO{SlotInt("best_of", 3)} ({RoundsToWin} parcours réussis pour gagner). 5 s pour acheter, mort = parcours perdu.");
        ExpectRestart(2);
        Server.ExecuteCommand("mp_warmup_end; mp_restartgame 2");
    }

    private void EndPrefire(bool won)
    {
        ScenarioLive = false;
        _pfFaceTimer?.Kill();
        _pfFaceTimer = null;
        if (won)
        {
            Ap.Check($"{MapItemName} - Prefire Victory");
            Announce($"Prefire gagné {_boWon}-{_boLost} sur {MapItemName} !");
            CheckGoal();
        }
        else Announce($"Prefire perdu {_boWon}-{_boLost}. !ap pour rejouer.");
        State.CurrentScenario = "";
        State.Save();
        Server.ExecuteCommand("mp_ignore_round_win_conditions 0; mp_buy_anywhere 0; mp_give_player_c4 1; mp_roundtime 1.92; mp_buytime 20; bot_kick; bot_quota 0");
    }

    private void RegisterPrefire()
    {
        RegisterListener<Listeners.OnMapStart>(_ => { _pfFaceTimer?.Kill(); _pfFaceTimer = null; _pfPoints = new(); _pfAssigned.Clear(); });
        RegisterEventHandler<EventPlayerDisconnect>((e, _) =>
        {
            if (PrefireLive && e.Userid is { IsValid: true, IsBot: true } p) OnPrefireDisconnect(p);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundPrestart>((_, _) =>
        {
            _attemptOver = false;
            _pfAssigned.Clear();
            Array.Fill(_pfState, PfPoint.Free);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerSpawn>((e, _) =>
        {
            if (!PrefireLive || e.Userid is not { IsValid: true } p) return HookResult.Continue;
            if (!p.IsBot)
            {
                if (_pfStart is { } st)
                    AddTimer(0.3f, () => p.PlayerPawn.Value?.Teleport(V(st.Pos), new QAngle(0, st.Ang[1], 0), new Vector(0, 0, 0)));
                return HookResult.Continue;
            }
            if (p.TeamNum != (byte)CsTeam.CounterTerrorist) return HookResult.Continue;
            PlaceBot(p);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerDeath>((e, _) =>
        {
            if (!PrefireLive || e.Userid is not { IsValid: true } dead) return HookResult.Continue;
            if (dead.IsBot && _pfAssigned.Remove(dead.Slot, out var di) && di < _pfState.Length)
            {
                _pfState[di] = PfPoint.Dead;
                // the next point of the course gets this bot back
                if (!_attemptOver && Array.IndexOf(_pfState, PfPoint.Free) >= 0)
                    AddTimer(1f, () => { if (PrefireLive && !_attemptOver && dead is { IsValid: true, PawnIsAlive: false }) dead.Respawn(); });
            }
            if (_attemptOver) return HookResult.Continue;
            var rules = Utilities.GetGameRules();
            if (!dead.IsBot)
            {
                _attemptOver = true;
                _boLost++;
                Announce($"parcours perdu ({_boWon}-{_boLost})");
                rules?.TerminateRound(3f, RoundEndReason.CTsWin);
            }
            else if (_pfState.Length > 0 && _pfState.All(st => st == PfPoint.Dead))
            {
                _attemptOver = true;
                _boWon++;
                Announce($"parcours réussi ({_boWon}-{_boLost})");
                if (Ap.SlotData.TryGetValue("round_locations", out var rl) && Convert.ToInt64(rl) == 1)
                    Ap.Check($"{MapItemName} - Prefire Round {_boWon} Won");
                rules?.TerminateRound(3f, RoundEndReason.TerroristsWin);
            }
            else return HookResult.Continue;
            if (_boWon >= RoundsToWin) AddTimer(2f, () => EndPrefire(true));
            else if (_boLost >= RoundsToWin) AddTimer(2f, () => EndPrefire(false));
            return HookResult.Continue;
        });
    }

    // a bot kicked (quota manager) while holding a point frees it for its replacement
    private void OnPrefireDisconnect(CCSPlayerController p)
    {
        if (!_pfAssigned.Remove(p.Slot, out var i) || i >= _pfState.Length) return;
        if (_pfState[i] == PfPoint.Held) _pfState[i] = PfPoint.Free;
    }

    private static Vector V(float[] a) => new(a[0], a[1], a[2]);

    /// A CT bot of the course: on its point (twice, the spawn tick overrides a teleport), frozen,
    /// PP-Bizon + kevlar without helmet, 100 HP, no money.
    private void PlaceBot(CCSPlayerController bot)
    {
        if (!_pfAssigned.TryGetValue(bot.Slot, out var idx))
        {
            idx = Array.IndexOf(_pfState, PfPoint.Free);
            if (idx < 0)
            {
                // a bot added by the quota manager with no point left (all held or dead): out of the round
                AddTimer(0.3f, () => { if (bot is { IsValid: true, PawnIsAlive: true }) bot.PlayerPawn.Value?.CommitSuicide(false, true); });
                return;
            }
            _pfAssigned[bot.Slot] = idx;
            _pfState[idx] = PfPoint.Held;
        }
        var (pos, ang) = _pfPoints[idx];
        foreach (var delay in new[] { 0.25f, 0.5f })
            AddTimer(delay, () =>
            {
                if (bot is not { IsValid: true, PawnIsAlive: true } || bot.PlayerPawn.Value is not { } pawn) return;
                pawn.Teleport(V(pos), new QAngle(0, ang[1], 0), new Vector(0, 0, 0));
                pawn.MoveType = MoveType_t.MOVETYPE_NONE;
                Schema.SetSchemaValue(pawn.Handle, "CBaseEntity", "m_nActualMoveType", (int)MoveType_t.MOVETYPE_NONE);
                Utilities.SetStateChanged(pawn, "CBaseEntity", "m_MoveType");
            });
        AddTimer(0.6f, () =>
        {
            if (bot is not { IsValid: true, PawnIsAlive: true } || bot.PlayerPawn.Value is not { } pawn) return;
            if (bot.InGameMoneyServices is { } m) { m.Account = 0; Utilities.SetStateChanged(bot, "CCSPlayerController", "m_pInGameMoneyServices"); }
            bot.RemoveWeapons();
            AddTimer(0.2f, () =>
            {
                if (bot is not { IsValid: true, PawnIsAlive: true } || bot.PlayerPawn.Value is not { } pw) return;
                bot.GiveNamedItem("weapon_knife");
                bot.GiveNamedItem(PrefireWeapon);
                bot.GiveNamedItem(Catalog.Kevlar);
                pw.Health = 100;
                Utilities.SetStateChanged(pw, "CBaseEntity", "m_iHealth");
                AddTimer(0.1f, () => { if (bot.IsValid) bot.ExecuteClientCommandFromServer("slot1"); });
            });
        });
    }

    /// Every 5 s, a bot that sees the player (or that he sees) turns toward his head; their own AI
    /// then aims and shoots (option A, chambior).
    private void FaceSeenPlayers()
    {
        if (!PrefireLive) return;
        var humans = Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false, PawnIsAlive: true } && p.PlayerPawn.Value?.AbsOrigin != null).ToList();
        if (humans.Count == 0) return;
        foreach (var bot in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: true, PawnIsAlive: true }))
        {
            if (bot.PlayerPawn.Value is not { AbsOrigin: { } from } pawn) continue;
            var target = humans.Where(h => SeenBy(h.PlayerPawn.Value!, bot.Slot) || SeenBy(pawn, h.Slot))
                .MinBy(h => (h.PlayerPawn.Value!.AbsOrigin! - from).Length());
            if (target?.PlayerPawn.Value is not { } tp) continue;
            var to = tp.AbsOrigin!;
            float dx = to.X - from.X, dy = to.Y - from.Y;
            var dz = to.Z + tp.ViewOffset.Z - (from.Z + pawn.ViewOffset.Z);
            var yaw = (float)(Math.Atan2(dy, dx) * 180 / Math.PI);
            var pitch = (float)(-Math.Atan2(dz, Math.Sqrt(dx * dx + dy * dy)) * 180 / Math.PI);
            pawn.Teleport(null, new QAngle(0, yaw, 0), null);
            var eye = pawn.EyeAngles;
            eye.X = pitch;
            eye.Y = yaw;
            Utilities.SetStateChanged(pawn, "CCSPlayerPawn", "m_angEyeAngles");
        }
    }

    /// Radar visibility computed by the game: the bits of SpottedByMask are controller slots.
    private static bool SeenBy(CCSPlayerPawn target, int slot)
    {
        var mask = target.EntitySpottedState.SpottedByMask;
        var i = slot / 32;
        return i < mask.Length && (mask[i] & (1u << (slot % 32))) != 0;
    }
}
