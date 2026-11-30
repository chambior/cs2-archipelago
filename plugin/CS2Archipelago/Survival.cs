using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Entities.Constants;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Survival (brief 4.4): free-for-all deathmatch against 15 bots that respawn, made with the game's
/// own settings in competitive (mp_teammates_are_enemies, respawn on death, random spawns): no mode
/// change. 25 kills without dying = won (Wins Required times); a death = the attempt starts over at
/// once. No allied bots (brief 4.5). Bots: $6000 of gear at each spawn (brief 4.4).
public partial class ApPlugin
{
    private const int SurvivalBots = 15, SurvivalKills = 25;
    private int _svKills, _svWins;
    private bool _svOver;

    private bool SurvivalLive => ScenarioLive && State.CurrentScenario == "Survival";

    private void StartSurvival(bool resume = false)
    {
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
        if (me == null) return;
        if (!resume) _svWins = 0;
        if (me.TeamNum is not ((byte)CsTeam.Terrorist or (byte)CsTeam.CounterTerrorist)) me.ChangeTeam(CsTeam.Terrorist);
        Server.ExecuteCommand(string.Join("; ",
            "sv_cheats 0", "mp_ignore_round_win_conditions 1", "mp_teammates_are_enemies 1", "mp_randomspawn 1",
            "mp_respawn_on_death_t 1", "mp_respawn_on_death_ct 1", "mp_respawn_immunitytime 2",
            "mp_freezetime 5", "mp_buy_anywhere 1", "mp_buytime 9999", "mp_roundtime 60", "mp_roundtime_defuse 60",
            "mp_give_player_c4 0", "mp_maxrounds 99", "mp_halftime 0", "mp_match_can_clinch 0", "mp_warmuptime 0",
            "mp_limitteams 0", "mp_autoteambalance 0", "sv_infinite_ammo 0", "mp_round_restart_delay 3",
            "bot_stop 0", "bot_dont_shoot 0", "bot_difficulty 3"));
        NoTeamDamageKick();
        ApplyEconomyCvars();
        ScenarioLive = true;
        if (resume) return;
        // 15 bots, split over both teams (10 per team at most); everyone is an enemy
        Server.ExecuteCommand($"bot_kick; bot_quota_mode normal; bot_join_team any; bot_quota {SurvivalBots}");
        Announce($"Survie sur {MapItemName} : chacun pour soi contre {SurvivalBots} bots qui réapparaissent. " +
                 $"{SurvivalKills} kills sans mourir pour gagner ({WinsRequired} fois) ; mort = on recommence.");
        ExpectRestart(2);
        Server.ExecuteCommand("mp_warmup_end; mp_restartgame 2");
    }

    /// The deathmatch settings are taken back by every other scenario start (they set what they need);
    /// these are the ones only Survival sets.
    private void LeaveSurvivalSettings() =>
        Server.ExecuteCommand("mp_teammates_are_enemies 0; mp_randomspawn 0; mp_respawn_on_death_t 0; mp_respawn_on_death_ct 0");

    private void RegisterSurvival()
    {
        RegisterEventHandler<EventRoundPrestart>((_, _) =>
        {
            if (!SurvivalLive) return HookResult.Continue;
            _svOver = false;
            _svKills = 0;
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerSpawn>((e, _) =>
        {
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
                _svOver = true;
                Announce($"mort à {_svKills} kills : on recommence");
                Utilities.GetGameRules()?.TerminateRound(1f, RoundEndReason.CTsWin);
                return HookResult.Continue;
            }
            if (e.Attacker is not { IsValid: true, IsBot: false } || e.Userid is not { IsValid: true }) return HookResult.Continue;
            _svKills++;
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
