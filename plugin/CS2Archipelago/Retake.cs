using System.Text.Json.Nodes;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Retake (brief 4.4, chambior 2026-12-01): the player is CT at his normal spawn (with his allied
/// bots), 4 T bots ($6000 of gear) wait on the site where the bomb is already planted (the Defense
/// site of the map, data/maps). Normal round rules; the bomb defused = a win (Wins Required times),
/// anything else = the next round.
/// Spots on the site: the Defense player start and bomb spot, then the recorded points nearest to
/// the bomb (prefire, defense), no new recording needed.
public partial class ApPlugin
{
    private const int RetakeBots = 4;
    private const float RetakeTimer = 40;
    private int _rtWins;
    private DefenseSetup? _rtSite;
    private List<(float[] Pos, float Yaw)> _rtSpots = new();
    private int _rtNext;

    private bool RetakeLive => ScenarioLive && State.CurrentScenario == "Retake";

    /// The site: the map's Defense site (recorded bomb spot), or another one named in the map file
    /// (scenarios.retake.site; Overpass: B, chambior), then found with the game's bombsite center.
    /// The T bots' spots: the map's deathmatch spawns around the bomb (on the floor, made by the
    /// mappers), then the recorded points nearby (Defense start and bomb, prefire).
    private void LoadRetakeSpots()
    {
        _rtSpots = new();
        _rtSite = LoadDefense();
        static float D2(float[] p, float[] q) => MathF.Sqrt((p[0] - q[0]) * (p[0] - q[0]) + (p[1] - q[1]) * (p[1] - q[1]));
        var want = MapDoc(Server.MapName)?["scenarios"]?["retake"]?["site"]?.ToString();
        if (want != null && (_rtSite == null || want != _rtSite.Site))
        {
            var res = Utilities.FindAllEntitiesByDesignerName<CCSPlayerResource>("cs_player_manager").FirstOrDefault();
            var c = want == "B" ? res?.BombsiteCenterB : res?.BombsiteCenterA;
            if (c == null || c.X == 0 && c.Y == 0 && c.Z == 0) { Log($"retake: no bombsite center for {want} yet"); _rtSite = null; return; }
            float[] center = [c.X, c.Y, c.Z];
            _rtSite = new DefenseSetup(want, RetakeTimer, 0, 0, center, [0, 0, 0], center, []);
        }
        if (_rtSite == null) return;
        var bomb = _rtSite.BombPos;
        var dm = Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("info_deathmatch_spawn")
            .Where(e => e.AbsOrigin != null).Select(e => (Pos: new[] { e.AbsOrigin!.X, e.AbsOrigin.Y, e.AbsOrigin.Z }, Yaw: e.AbsRotation?.Y ?? 0f))
            .Where(sp => D2(sp.Pos, bomb) < 1000 && Math.Abs(sp.Pos[2] - bomb[2]) < 250)
            .OrderBy(sp => D2(sp.Pos, bomb)).Take(8).ToList();
        _rtSpots.AddRange(dm);
        if (_rtSite.Spawns.Count > 0)      // the recorded Defense site: its own points too
        {
            _rtSpots.Add((_rtSite.PlayerPos, _rtSite.PlayerAng[1]));
            if (MapDoc(Server.MapName)?["points"] is JsonObject pts)
                _rtSpots.AddRange(pts.Select(kv => kv.Value).Where(v => v?["pos"] != null && v["kind"]?.ToString() is "prefire_bot")
                    .Select(v => (Pos: F(v!["pos"]!), Yaw: v["ang"] is { } a ? F(a)[1] : 0f))
                    .Where(sp => D2(sp.Pos, bomb) < 900 && Math.Abs(sp.Pos[2] - bomb[2]) < 200)
                    .OrderBy(sp => D2(sp.Pos, bomb)));
        }
        // a bomb found by the bombsite center may float: put it on the nearest spot's floor
        if (_rtSite.Spawns.Count == 0 && dm.Count > 0) _rtSite = _rtSite with { BombPos = dm[0].Pos };
        if (_rtSpots.Count == 0) _rtSpots.Add((bomb, 0));
    }

    /// The deathmatch spawns are made by the game the first time mp_randomspawn is on (none before,
    /// tested on Vertigo: 0, then 33 a second after, still there once it is off again).
    internal void EnsureDeathmatchSpawns(Action then)
    {
        if (Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("info_deathmatch_spawn").Any()) { then(); return; }
        var was = CounterStrikeSharp.API.Modules.Cvars.ConVar.Find("mp_randomspawn")?.GetPrimitiveValue<int>() ?? 0;
        Server.ExecuteCommand("mp_randomspawn 1");
        AddTimer(2f, () => { Server.ExecuteCommand($"mp_randomspawn {was}"); then(); });
    }

    internal System.Text.Json.Nodes.JsonObject RetakeSpotsInfo()
    {
        LoadRetakeSpots();
        EnsureDeathmatchSpawns(LoadRetakeSpots);      // ask again 2 s later when the map had none
        return new System.Text.Json.Nodes.JsonObject
        {
            ["map"] = Server.MapName, ["site"] = _rtSite?.Site, ["spots"] = _rtSpots.Count,
            ["bomb"] = _rtSite == null ? null : string.Join(" ", _rtSite.BombPos.Select(v => v.ToString("0"))),
        };
    }

    private void StartRetake(bool resume = false) => EnsureDeathmatchSpawns(() => StartRetakeNow(resume));

    private void StartRetakeNow(bool resume)
    {
        var me = Utilities.GetPlayers().FirstOrDefault(p => IsP(p));     // the player (or the test stand-in)
        if (me == null) return;
        LoadRetakeSpots();
        if (_rtSite == null || _rtSpots.Count == 0) { Announce($"pas de site enregistré sur {MapItemName}"); return; }
        if (!resume) _rtWins = 0;
        if (me.TeamNum != (byte)CsTeam.CounterTerrorist) me.ChangeTeam(CsTeam.CounterTerrorist);
        Server.ExecuteCommand(string.Join("; ",
            "sv_cheats 0", "sv_infinite_ammo 0", "mp_respawn_on_death_t 0", "mp_respawn_on_death_ct 0",
            "mp_buy_anywhere 0", "mp_buytime 20", "mp_freezetime 10", "mp_roundtime 1.92", "mp_roundtime_defuse 1.92",
            $"mp_c4timer {RetakeTimer}", "mp_ignore_round_win_conditions 0", "mp_give_player_c4 0", "mp_limitteams 0",
            "mp_autoteambalance 0", "mp_maxrounds 99", "mp_halftime 0", "mp_match_can_clinch 0", "mp_overtime_enable 0",
            "mp_warmuptime 0", "mp_round_restart_delay 5", "bot_stop 0", "bot_dont_shoot 0", $"bot_difficulty {State.BotDifficulty}"));
        NoTeamDamageKick();
        ApplyEconomyCvars();
        ScenarioLive = true;
        if (resume) return;
        SetupBots(CsTeam.CounterTerrorist, RetakeBots, AlliedBots);
        _teamsToEnforce = (CsTeam.CounterTerrorist, RetakeBots, AlliedBots);
        Announce($"Retake sur {MapItemName} (site {_rtSite.Site}) : bombe posée ({RetakeTimer:0} s), {RetakeBots} bots T sur le site, " +
                 $"{AlliedBots} allié(s). Désamorcer = gagné ({WinsRequired} fois).");
        ExpectRestart(3);
        Server.ExecuteCommand("mp_warmup_end; mp_restartgame 3");
    }

    private void RegisterRetake()
    {
        RegisterEventHandler<EventRoundPrestart>((_, _) =>
        {
            if (RetakeLive)
            {
                if (_rtSite == null || _rtSpots.Count == 0) LoadRetakeSpots();     // the bombsite center was not known yet
                _rtNext = 0; BalanceBots(RetakeBots, AlliedBots); ZeroBotMoney();
            }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            if (RetakeLive) { ZeroBotMoney(); AddTimer(1f, EquipBots); }
            return HookResult.Continue;
        });
        // the T bots: on the site, invisible until they stand there
        RegisterEventHandler<EventPlayerSpawn>((e, _) =>
        {
            if (!RetakeLive || _rtSpots.Count == 0 || e.Userid is not { IsValid: true, IsBot: true } b || b.TeamNum != (byte)CsTeam.Terrorist)
                return HookResult.Continue;
            var i = _rtNext++;
            var (pos, yaw) = _rtSpots[i % _rtSpots.Count];
            // more bots than spots: side by side
            var off = i / _rtSpots.Count * 40f;
            void Move(bool show)
            {
                if (b is not { IsValid: true, PawnIsAlive: true } || b.PlayerPawn.Value is not { } pawn) return;
                pawn.Teleport(new Vector(pos[0] + off, pos[1], pos[2] + 4), new QAngle(0, yaw, 0), new Vector(0, 0, 0));
                pawn.Render = System.Drawing.Color.FromArgb(show ? 255 : 0, 255, 255, 255);
                Utilities.SetStateChanged(pawn, "CBaseModelEntity", "m_clrRender");
            }
            AddTimer(0.1f, () => Move(false));
            AddTimer(0.4f, () => Move(true));
            return HookResult.Continue;
        });
        // the bomb, planted as the round goes live
        RegisterEventHandler<EventRoundFreezeEnd>((_, _) =>
        {
            if (RetakeLive && _rtSite is { } d) PlantDefenseBomb(d with { Timer = RetakeTimer });
            return HookResult.Continue;
        });
        // a bomb planted by the plugin: the round is ended here, in case the game does not do it
        RegisterEventHandler<EventBombExploded>((_, _) =>
        {
            if (RetakeLive) AddTimer(0.5f, () =>
            {
                if (Utilities.GetGameRules() is { RoundWinStatus: 0 } r)
                    r.TerminateRound(5f, CounterStrikeSharp.API.Modules.Entities.Constants.RoundEndReason.TargetBombed);
            });
            return HookResult.Continue;
        });
        RegisterEventHandler<EventBombDefused>((e, _) =>
        {
            if (!RetakeLive) return HookResult.Continue;
            _rtWins++;
            if (_rtWins >= WinsRequired)
            {
                Ap.Check($"{MapItemName} - Retake Victory");
                Announce($"Retake réussi sur {MapItemName} ! On continue (!ap pour changer).");
                CheckGoal();
                _rtWins = 0;
            }
            else
            {
                Announce($"bombe désamorcée ({_rtWins}/{WinsRequired})");
                if (Ap.SlotData.TryGetValue("round_locations", out var rl) && Convert.ToInt64(rl) == 1)
                    Ap.Check($"{MapItemName} - Retake Round {_rtWins} Won");
            }
            return HookResult.Continue;
        });
    }
}
