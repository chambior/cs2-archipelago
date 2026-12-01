using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Entities.Constants;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Survival (brief 4.4): free-for-all deathmatch against 15 bots that respawn, made with the game's
/// own settings in competitive (mp_teammates_are_enemies, respawn on death; spawns placed by the
/// plugin): no mode change. 25 kills = won (Wins Required times); a death costs 5 kills (chambior,
/// 25 without dying was too hard). No allied bots (brief 4.5). Bots: $6000 of gear at each spawn (brief 4.4).
public partial class ApPlugin
{
    private const int SurvivalBots = 15, SurvivalKills = 25;
    private int SurvivalDeathCost => (int)Math.Clamp(SlotInt("survival_death_cost", 5), 0, SurvivalKills);   // YAML (chambior)
    private int _svWins;
    private int _svKills { get => State.SurvivalKills; set { State.SurvivalKills = value; State.Save(); } }
    private bool _svOver;

    private bool SurvivalLive => ScenarioLive && State.CurrentScenario == "Survival";
    private List<(float[] Pos, float Yaw)> _svSpawns = new();
    private readonly Random _svRng = new();

    /// Spawn spots spread over the map: mp_randomspawn does nothing on these maps (chambior), so the
    /// plugin places everyone itself, on the map's deathmatch spawns when it has some, else on the
    /// points recorded in game (prefire, defense) and the team spawns.
    private void LoadSurvivalSpawns()
    {
        _svSpawns = new();
        foreach (var e in Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("info_deathmatch_spawn"))
            if (e.AbsOrigin is { } o) _svSpawns.Add(([o.X, o.Y, o.Z], e.AbsRotation?.Y ?? 0));
        if (_svSpawns.Count >= 16) { Log($"survival: {_svSpawns.Count} deathmatch spawns"); return; }
        if (MapDoc(Server.MapName)?["points"] is System.Text.Json.Nodes.JsonObject pts)
            foreach (var (_, pt) in pts)
                if (pt?["pos"] is { } pos && pt["kind"]?.ToString() is "prefire_bot" or "prefire_start" or "defense_bot" or "defense_player")
                    _svSpawns.Add((F(pos), pt["ang"] is { } a ? F(a)[1] : 0));
        foreach (var cls in new[] { "info_player_terrorist", "info_player_counterterrorist" })
            foreach (var e in Utilities.FindAllEntitiesByDesignerName<CBaseEntity>(cls).Take(5))
                if (e.AbsOrigin is { } o) _svSpawns.Add(([o.X, o.Y, o.Z], e.AbsRotation?.Y ?? 0));
        Log($"survival: {_svSpawns.Count} spawn spots (recorded points and team spawns)");
    }

    // spots given in the last seconds (everyone spawns at once at a round start, before being moved)
    private readonly List<(float[] Pos, float At, bool Human)> _svRecent = new();

    /// A random spot away from everyone: from every living player and every spot just given, and
    /// far from the human for a bot (a bot spawned inside chambior).
    private void PlaceSurvivor(CCSPlayerController p)
    {
        if (_svSpawns.Count == 0) return;
        var now = Server.CurrentTime;
        _svRecent.RemoveAll(r => now - r.At > 3);
        static float D(float[] a, float x, float y) => Math.Abs(a[0] - x) + Math.Abs(a[1] - y);
        var others = Utilities.GetPlayers().Where(x => x is { IsValid: true, PawnIsAlive: true } && x.Slot != p.Slot)
            .Select(x => (x.PlayerPawn.Value?.AbsOrigin, x.IsBot)).Where(x => x.AbsOrigin != null).ToList();
        bool Ok((float[] Pos, float Yaw) sp, float fromHuman, float fromAny) =>
            others.All(o => D(sp.Pos, o.AbsOrigin!.X, o.AbsOrigin.Y) > (o.IsBot ? fromAny : fromHuman))
            && _svRecent.All(r => D(sp.Pos, r.Pos[0], r.Pos[1]) > (r.Human ? fromHuman : fromAny));
        var near = p.IsBot ? 1500f : 1000f;
        var spots = _svSpawns.Where(sp => Ok(sp, near, 300)).ToList();
        if (spots.Count == 0) spots = _svSpawns.Where(sp => Ok(sp, 600, 150)).ToList();
        if (spots.Count == 0) spots = _svSpawns;
        var (pos, yaw) = spots[_svRng.Next(spots.Count)];
        _svRecent.Add((pos, now, !p.IsBot));
        foreach (var delay in new[] { 0.1f, 0.3f })
            AddTimer(delay, () =>
            {
                if (p is { IsValid: true, PawnIsAlive: true })
                    p.PlayerPawn.Value?.Teleport(new Vector(pos[0], pos[1], pos[2] + 4), new QAngle(0, yaw, 0), new Vector(0, 0, 0));
            });
    }

    private void StartSurvival(bool resume = false) => EnsureDeathmatchSpawns(() => StartSurvivalNow(resume));

    private void StartSurvivalNow(bool resume)
    {
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
        if (me == null) return;
        if (!resume) { _svWins = 0; _svKills = 0; }
        LoadSurvivalSpawns();
        if (me.TeamNum is not ((byte)CsTeam.Terrorist or (byte)CsTeam.CounterTerrorist)) me.ChangeTeam(CsTeam.Terrorist);
        Server.ExecuteCommand(string.Join("; ",
            "sv_cheats 0", "mp_ignore_round_win_conditions 1", "mp_teammates_are_enemies 1", "mp_randomspawn 1",
            "mp_respawn_on_death_t 1", "mp_respawn_on_death_ct 1", "mp_respawn_immunitytime 2",
            // the dead drop their gun (ammo for the player, chambior), nothing else; the guns on the
            // ground go away after a while (CleanGround: there were hundreds)
            "mp_death_drop_gun 1", "mp_death_drop_grenade 0", "mp_death_drop_defuser 0", "mp_death_drop_taser 0", "mp_death_drop_healthshot 0",
            "mp_freezetime 5", "mp_buy_anywhere 1", "mp_buytime 9999", "mp_roundtime 60", "mp_roundtime_defuse 60",
            "mp_give_player_c4 0", "mp_maxrounds 99", "mp_halftime 0", "mp_match_can_clinch 0", "mp_warmuptime 0",
            "mp_limitteams 0", "mp_autoteambalance 0", "sv_infinite_ammo 0", "mp_round_restart_delay 3",
            "bot_stop 0", "bot_dont_shoot 0", $"bot_difficulty {State.BotDifficulty}"));
        NoTeamDamageKick();
        ApplyEconomyCvars();
        ScenarioLive = true;
        if (resume) return;
        // 15 bots, split over both teams (10 per team at most); everyone is an enemy
        Server.ExecuteCommand($"bot_kick; bot_quota_mode normal; bot_join_team any; bot_quota {SurvivalBots}");
        Announce($"Survie sur {MapItemName} : chacun pour soi contre {SurvivalBots} bots qui réapparaissent. " +
                 $"{SurvivalKills} kills pour gagner ({WinsRequired} fois) ; une mort coûte {SurvivalDeathCost} kills.");
        ExpectRestart(2);
        Server.ExecuteCommand("mp_warmup_end; mp_restartgame 2");
    }

    /// The deathmatch settings are taken back by every other scenario start (they set what they need);
    /// these are the ones only Survival sets.
    private void LeaveSurvivalSettings() =>
        Server.ExecuteCommand("mp_teammates_are_enemies 0; mp_randomspawn 0; mp_respawn_on_death_t 0; mp_respawn_on_death_ct 0; " +
                              "mp_death_drop_gun 1; mp_death_drop_grenade 2; mp_death_drop_defuser 1; mp_death_drop_taser 1; mp_death_drop_healthshot 1");

    private readonly Dictionary<uint, float> _groundSeen = new();
    private const float GroundLife = 20f;

    /// Weapons lying on the ground (no owner) for more than 20 s are removed (not held: safe to kill).
    private void CleanGround()
    {
        if (!SurvivalLive) { _groundSeen.Clear(); return; }
        var now = Server.CurrentTime;
        var seen = new HashSet<uint>();
        foreach (var ent in Utilities.GetAllEntities())
        {
            if (ent is not { IsValid: true } || !ent.DesignerName.StartsWith("weapon_")) continue;
            var w = new CBasePlayerWeapon(ent.Handle);
            if (w.OwnerEntity.IsValid) continue;
            seen.Add(ent.Index);
            if (!_groundSeen.TryGetValue(ent.Index, out var first)) _groundSeen[ent.Index] = now;
            else if (now - first > GroundLife) { w.AcceptInput("Kill"); _groundSeen.Remove(ent.Index); }
        }
        foreach (var k in _groundSeen.Keys.Where(k => !seen.Contains(k)).ToList()) _groundSeen.Remove(k);
    }

    /// The kill count on screen at each kill and death (chambior).
    private void ShowSurvivalCount()
    {
        foreach (var p in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false }))
            p.PrintToCenter($"{_svKills} / {SurvivalKills} kills");
    }

    private void RegisterSurvival()
    {
        RegisterListener<Listeners.OnMapStart>(_ => { _svSpawns = new(); _groundSeen.Clear(); });
        AddTimer(5f, CleanGround, CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);
        RegisterEventHandler<EventRoundPrestart>((_, _) =>
        {
            if (!SurvivalLive) return HookResult.Continue;
            _svOver = false;      // the kill count goes on across rounds (a death starts a new round)
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerSpawn>((e, _) =>
        {
            if (SurvivalLive && e.Userid is { IsValid: true } sp)
            {
                if (_svSpawns.Count == 0) LoadSurvivalSpawns();
                PlaceSurvivor(sp);
            }
            if (SurvivalLive && e.Userid is { IsValid: true, IsBot: true } b)
                AddTimer(0.3f, () =>
                {
                    if (b is not { IsValid: true, PawnIsAlive: true }) return;
                    if (b.InGameMoneyServices is { } m) { m.Account = 0; Utilities.SetStateChanged(b, "CCSPlayerController", "m_pInGameMoneyServices"); }
                    EquipBot(b, 6000);
                });
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerDeath>((e, _) =>
        {
            if (!SurvivalLive || _svOver) return HookResult.Continue;
            if (e.Userid is { IsValid: true, IsBot: false })
            {
                // a death costs 5 kills, it does not start over (chambior: 25 without dying is too hard);
                // the player respawns like the bots
                // and a fresh round (chambior), the count kept
                _svKills = Math.Max(0, _svKills - SurvivalDeathCost);
                _svOver = true;
                Announce($"mort : -{SurvivalDeathCost} kills ({_svKills}/{SurvivalKills}), nouveau round");
                ShowSurvivalCount();
                Utilities.GetGameRules()?.TerminateRound(2f, RoundEndReason.CTsWin);
                return HookResult.Continue;
            }
            if (e.Attacker is not { IsValid: true, IsBot: false } || e.Userid is not { IsValid: true }) return HookResult.Continue;
            _svKills++;
            ShowSurvivalCount();
            if (_svKills % 5 == 0 && _svKills < SurvivalKills) Announce($"{_svKills}/{SurvivalKills} kills");
            if (_svKills < SurvivalKills) return HookResult.Continue;
            _svOver = true;
            _svWins++;
            Utilities.GetGameRules()?.TerminateRound(3f, RoundEndReason.TerroristsWin);
            if (_svWins >= WinsRequired)
            {
                Ap.Check($"{MapItemName} - Survival Victory");
                Announce($"Survie réussie sur {MapItemName} ! Nouvelle survie dans 5 s (!ap pour changer).");
                CheckGoal();
                AddTimer(5f, () => { if (State.CurrentScenario == "Survival" && Server.MapName == State.CurrentMap) StartSurvival(); });
            }
            else
            {
                Announce($"survie réussie ({_svWins}/{WinsRequired})");
                if (Ap.SlotData.TryGetValue("round_locations", out var rl) && Convert.ToInt64(rl) == 1)
                    Ap.Check($"{MapItemName} - Survival Round {_svWins} Won");
            }
            return HookResult.Continue;
        });
    }
}
