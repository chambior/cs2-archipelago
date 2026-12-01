using System.Text.Json.Nodes;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Entities.Constants;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Defense (brief 4.4, flow decided with chambior on the cs2-devtools prototype, NOTES.md):
/// one site per map. The player (T) starts at defense_player with 5 s of freeze time to buy
/// anywhere; at the end of the freeze time a bomb is planted at defense_bomb (50 s) and one CT
/// bot (with a defuse kit) appears every 3 s on the site's defense_bot points, 10 alive at most.
/// Bomb exploded = won; defused or the player dead = the attempt starts over at once (not counted).
/// Won Wins Required times (YAML) = the victory location, then a new run.
public partial class ApPlugin
{
    private sealed record DefenseSetup(string Site, float Timer, float Every, int Max,
        float[] PlayerPos, float[] PlayerAng, float[] BombPos, List<(float[] Pos, float[] Ang)> Spawns);

    private DefenseSetup? _def;
    private float _pluginPlantUntil;
    private CounterStrikeSharp.API.Modules.Timers.Timer? _defBots;
    private int _defNext, _defWins;
    private bool _defOver;

    private bool DefenseLive => ScenarioLive && State.CurrentScenario == "Defense";

    private DefenseSetup? LoadDefense()
    {
        var doc = MapDoc(Server.MapName);
        if (doc?["points"] is not JsonObject pts) return null;
        var cfg = doc["scenarios"]?["defense"];
        var site = cfg?["sites"]?[0]?.ToString() ?? "A";
        JsonNode? Kind(string k) => pts.FirstOrDefault(kv => kv.Value?["kind"]?.ToString() == k && kv.Value["site"]?.ToString() == site).Value;
        var player = Kind("defense_player");
        if (player == null) return null;
        var bomb = Kind("defense_bomb") ?? player;
        var spawns = pts.Where(kv => kv.Value?["kind"]?.ToString() == "defense_bot" && kv.Value["site"]?.ToString() == site)
            .OrderBy(kv => kv.Key).Select(kv => (F(kv.Value!["pos"]!), F(kv.Value!["ang"]!))).ToList();
        if (spawns.Count == 0) return null;
        double Num(string k, double d) => cfg?[k]?.GetValue<double>() ?? d;
        return new DefenseSetup(site, (float)Num("bomb_timer_s", 50), (float)Num("bot_spawn_every_s", 3), (int)Num("bots", 10),
            F(player["pos"]!), F(player["ang"]!), F(bomb["pos"]!), spawns);
    }

    private void StartDefense(bool resume = false)
    {
        _def = LoadDefense();
        if (_def == null) { Announce($"pas de défense enregistrée sur {MapItemName}"); return; }
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
        if (me == null) return;
        if (!resume) _defWins = 0;
        if (me.TeamNum != (byte)CsTeam.Terrorist) me.ChangeTeam(CsTeam.Terrorist);
        Server.ExecuteCommand(string.Join("; ",
            "sv_cheats 0", "mp_ignore_round_win_conditions 1", "mp_respawn_on_death_t 0", "mp_respawn_on_death_ct 0",
            $"mp_c4timer {_def.Timer}", "mp_freezetime 5", "mp_buy_anywhere 1", "mp_buytime 9999", "mp_roundtime 60",
            "mp_roundtime_defuse 60", "mp_give_player_c4 0", "mp_maxrounds 99", "mp_halftime 0", "mp_match_can_clinch 0",
            "mp_warmuptime 0", "mp_limitteams 0", "mp_autoteambalance 0", "sv_infinite_ammo 0", "mp_round_restart_delay 3",
            "bot_stop 0", "bot_dont_shoot 0", $"bot_difficulty {State.BotDifficulty}"));
        NoTeamDamageKick();
        ApplyEconomyCvars();
        ScenarioLive = true;
        if (resume) return;
        Server.ExecuteCommand("bot_kick; bot_quota_mode normal; bot_join_team ct; bot_quota 0");
        Announce($"Défense sur {MapItemName} (site {_def.Site}) : 5 s pour acheter, puis bombe posée ({_def.Timer:0} s) et un bot CT toutes les {_def.Every:0} s. " +
                 $"Bombe qui explose = gagné ({WinsRequired} fois) ; désamorcée ou mort = on recommence.");
        ExpectRestart(2);
        Server.ExecuteCommand("mp_warmup_end; mp_restartgame 2");
    }

    private void RegisterDefense()
    {
        RegisterListener<Listeners.OnMapStart>(_ => { _defBots?.Kill(); _defBots = null; _def = null; });
        RegisterEventHandler<EventRoundPrestart>((_, _) =>
        {
            if (!DefenseLive) return HookResult.Continue;
            _defOver = false;
            _defBots?.Kill();
            _defBots = null;
            Server.ExecuteCommand("bot_kick; bot_quota 0");
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerSpawn>((e, _) =>
        {
            if (!DefenseLive || _def is not { } d || e.Userid is not { IsValid: true, IsBot: false } p) return HookResult.Continue;
            AddTimer(0.3f, () => p.PlayerPawn.Value?.Teleport(V(d.PlayerPos), new QAngle(0, d.PlayerAng[1], 0), new Vector(0, 0, 0)));
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundFreezeEnd>((_, _) =>
        {
            if (!DefenseLive || _def is not { } d) return HookResult.Continue;
            PlantDefenseBomb(d);
            _defNext = 0;
            _defBots?.Kill();
            _defBots = AddTimer(d.Every, () => SpawnDefenseBot(d), CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);
            SpawnDefenseBot(d);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventBombExploded>((_, _) =>
        {
            if (!DefenseLive || _defOver) return HookResult.Continue;
            _defOver = true;
            _defBots?.Kill();
            _defWins++;
            Utilities.GetGameRules()?.TerminateRound(3f, RoundEndReason.TerroristsWin);
            if (_defWins >= WinsRequired)
            {
                Ap.Check($"{MapItemName} - Defense Victory");
                Announce($"Défense réussie sur {MapItemName} ! Nouvelle défense dans 5 s (!ap pour changer).");
                CheckGoal();
                AddTimer(5f, () => { if (State.CurrentScenario == "Defense" && Server.MapName == State.CurrentMap) StartDefense(); });
            }
            else
            {
                Announce($"défense réussie ({_defWins}/{WinsRequired})");
                if (Ap.SlotData.TryGetValue("round_locations", out var rl) && Convert.ToInt64(rl) == 1)
                    Ap.Check($"{MapItemName} - Defense Round {_defWins} Won");
            }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventBombDefused>((_, _) =>
        {
            if (DefenseLive) DefenseRetry("bombe désamorcée : on recommence");
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerDeath>((e, _) =>
        {
            if (DefenseLive && e.Userid is { IsValid: true, IsBot: false }) DefenseRetry("mort : on recommence");
            return HookResult.Continue;
        });
    }

    private void DefenseRetry(string why)
    {
        if (_defOver) return;
        _defOver = true;
        _defBots?.Kill();
        Announce(why);
        Utilities.GetGameRules()?.TerminateRound(1f, RoundEndReason.CTsWin);
    }

    /// A planted bomb made by the plugin (the player carries none): planted_c4 + the bomb_planted event.
    private void PlantDefenseBomb(DefenseSetup d)
    {
        var c4 = Utilities.CreateEntityByName<CPlantedC4>("planted_c4");
        if (c4 == null) { Log("defense: could not create the bomb"); return; }
        c4.Teleport(V(d.BombPos), new QAngle(0, 0, 0), new Vector(0, 0, 0));
        c4.BombTicking = true;
        c4.TimerLength = d.Timer;
        c4.C4Blow = Server.CurrentTime + d.Timer;
        c4.BombSite = d.Site == "B" ? 1 : 0;
        c4.DispatchSpawn();
        if (Utilities.GetGameRules() is { } rules) rules.BombPlanted = true;
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
        // the plugin's own plant: no achievement for it (in the player's name, it gave him a false Short
        // Fuse in Retake, first real seed 2026-12-01)
        _pluginPlantUntil = Server.CurrentTime + 1;
        new EventBombPlanted(true) { Userid = me, Site = c4.BombSite }.FireEvent(false);
    }

    /// One CT bot on the next defense_bot point (round robin): a dead bot comes back, else the quota
    /// grows by one. It is invisible until it stands on its point (it appears at the CT spawn first).
    private void SpawnDefenseBot(DefenseSetup d)
    {
        if (!DefenseLive || _defOver) return;
        var bots = Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: true }).ToList();
        if (bots.Count(b => b.PawnIsAlive) >= d.Max) return;
        var (pos, ang) = d.Spawns[_defNext++ % d.Spawns.Count];
        void Place(CCSPlayerController b)
        {
            void Move(bool show)
            {
                if (b is not { IsValid: true, PawnIsAlive: true } || b.PlayerPawn.Value is not { } pawn) return;
                pawn.Teleport(V(pos), new QAngle(0, ang[1], 0), new Vector(0, 0, 0));
                pawn.Render = System.Drawing.Color.FromArgb(show ? 255 : 0, 255, 255, 255);
                Utilities.SetStateChanged(pawn, "CBaseModelEntity", "m_clrRender");
            }
            Server.NextFrame(() => Move(false));
            AddTimer(0.15f, () => Move(true));
            // $6000 of gear like the enemies of the other scenarios (chambior), the kit included
            AddTimer(0.2f, () =>
            {
                EquipBot(b, 6000, smokes: false);     // no smokes in Defense (chambior: everywhere, unbearable)
                // always a kit (chambior), even when the $6000 went into an AWP
                if (b is { IsValid: true, PawnIsAlive: true } && b.PlayerPawn.Value?.ItemServices is { } isv
                    && !new CCSPlayer_ItemServices(isv.Handle).HasDefuser) b.GiveNamedItem(Catalog.Defuser);
            });
        }
        var dead = bots.FirstOrDefault(b => !b.PawnIsAlive);
        if (dead != null) { dead.Respawn(); Place(dead); return; }
        if (bots.Count >= d.Max) return;
        var before = bots.Select(b => b.Slot).ToHashSet();
        Server.ExecuteCommand($"bot_quota {bots.Count + 1}");
        AddTimer(1f, () =>
        {
            foreach (var b in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: true } && !before.Contains(p.Slot)))
            {
                if (!b.PawnIsAlive) b.Respawn();
                Place(b);
            }
        });
    }
}
