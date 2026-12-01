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

    private void LoadRetakeSpots()
    {
        _rtSpots = new();
        _rtSite = LoadDefense();
        // another site than the Defense one (scenarios.retake.site in the map file; Overpass: B, chambior):
        // the game's bombsite center, and the map's deathmatch spawns around it (spots on the floor)
        var want = MapDoc(Server.MapName)?["scenarios"]?["retake"]?["site"]?.ToString();
        if (want != null && (_rtSite == null || want != _rtSite.Site))
        {
            var res = Utilities.FindAllEntitiesByDesignerName<CCSPlayerResource>("cs_player_manager").FirstOrDefault();
            var c = want == "B" ? res?.BombsiteCenterB : res?.BombsiteCenterA;
            if (c == null) { Log("retake: no bombsite center"); _rtSite = null; return; }
            float[] center = [c.X, c.Y, c.Z];
            static float D2(float[] p, float[] q) => MathF.Sqrt((p[0] - q[0]) * (p[0] - q[0]) + (p[1] - q[1]) * (p[1] - q[1]));
            var dm = Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("info_deathmatch_spawn")
                .Where(e => e.AbsOrigin != null).Select(e => (Pos: new[] { e.AbsOrigin!.X, e.AbsOrigin.Y, e.AbsOrigin.Z }, Yaw: e.AbsRotation?.Y ?? 0f))
                .Where(s => D2(s.Pos, center) < 1000 && Math.Abs(s.Pos[2] - center[2]) < 250)
                .OrderBy(s => D2(s.Pos, center)).ToList();
            if (dm.Count == 0) { Log($"retake: no spot around site {want}"); _rtSite = null; return; }
            _rtSpots = dm.Take(8).ToList();
            var bomb = dm[0].Pos;
            _rtSite = new DefenseSetup(want, RetakeTimer, 0, 0, bomb, [0, 0, 0], bomb, []);
            Log($"retake: site {want}, center {center[0]:0} {center[1]:0} {center[2]:0}, {dm.Count} spots around");
            return;
        }
        if (_rtSite == null) return;
        var b = _rtSite.BombPos;
        static float D(float[] p, float[] q) => MathF.Sqrt((p[0] - q[0]) * (p[0] - q[0]) + (p[1] - q[1]) * (p[1] - q[1]));
        _rtSpots.Add((_rtSite.PlayerPos, _rtSite.PlayerAng[1]));
        if (D(_rtSite.BombPos, _rtSite.PlayerPos) > 60) _rtSpots.Add((_rtSite.BombPos, _rtSite.PlayerAng[1]));
        if (MapDoc(Server.MapName)?["points"] is JsonObject pts)
            _rtSpots.AddRange(pts.Select(kv => kv.Value).Where(v => v?["pos"] != null && v["kind"]?.ToString() is "prefire_bot")
                .Select(v => (Pos: F(v!["pos"]!), Yaw: v["ang"] is { } a ? F(a)[1] : 0f))
                .Where(s => D(s.Pos, b) < 900 && Math.Abs(s.Pos[2] - b[2]) < 200)
                .OrderBy(s => D(s.Pos, b)));
    }

    internal System.Text.Json.Nodes.JsonObject RetakeSpotsInfo()
    {
        LoadRetakeSpots();
        return new System.Text.Json.Nodes.JsonObject
        {
            ["map"] = Server.MapName, ["site"] = _rtSite?.Site, ["spots"] = _rtSpots.Count,
            ["bomb"] = _rtSite == null ? null : string.Join(" ", _rtSite.BombPos.Select(v => v.ToString("0"))),
        };
    }

    private void StartRetake(bool resume = false)
    {
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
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
            "mp_warmuptime 0", "mp_round_restart_delay 5", "bot_stop 0", "bot_dont_shoot 0", "bot_difficulty 3"));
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
            if (RetakeLive) { _rtNext = 0; BalanceBots(RetakeBots, AlliedBots); ZeroBotMoney(); }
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
