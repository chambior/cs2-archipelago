using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Boss (brief 4.4): rounds against enemy bots with 500 HP, no bomb (chambior: the player has to
/// fight; time out = lost); the player is T, allied bots with him (brief 4.5). A round won = a win (Wins Required
/// times for the victory location, then a new run); a round lost is just the next round.
/// It runs on the Classic machinery (bots rebalanced and equipped for $6000 each round, the bomb
/// handed to the player), with no halftime and no match end.
public partial class ApPlugin
{
    private const int BossBots = 3, BossHealth = 500;
    private int _bossWins;

    private bool BossLive => ScenarioLive && State.CurrentScenario == "Boss";
    /// Classic and Boss share the bomb-round machinery (Scenarios.cs).
    private bool BombRoundsLive => ScenarioLive && State.CurrentScenario is "Classic" or "Boss";
    private int EnemyBots => State.CurrentScenario == "Boss" ? BossBots : 5;

    private void StartBoss(bool resume = false)
    {
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
        if (me == null) return;
        if (!resume) _bossWins = 0;
        if (me.TeamNum != (byte)CsTeam.Terrorist) me.ChangeTeam(CsTeam.Terrorist);
        Server.ExecuteCommand(string.Join("; ",
            "sv_cheats 0", "sv_infinite_ammo 0", "mp_respawn_on_death_t 0", "mp_respawn_on_death_ct 0",
            "mp_buy_anywhere 0", "mp_buytime 20", "mp_freezetime 15", "mp_roundtime 1.92", "mp_roundtime_defuse 1.92",
            "mp_ignore_round_win_conditions 0", "mp_give_player_c4 0", "mp_limitteams 0", "mp_autoteambalance 0",
            "mp_maxrounds 99", "mp_halftime 0", "mp_match_can_clinch 0", "mp_overtime_enable 0",
            "mp_match_end_restart 0", "mp_match_end_changelevel 0", "mp_warmuptime 0", "mp_round_restart_delay 5"));
        NoTeamDamageKick();
        ApplyEconomyCvars();
        ScenarioLive = true;
        if (resume) return;
        SetupBots(CsTeam.Terrorist, BossBots, AlliedBots);
        _teamsToEnforce = (CsTeam.Terrorist, BossBots, AlliedBots);
        Announce($"Boss sur {MapItemName} : {BossBots} bots CT à {BossHealth} PV, {AlliedBots} allié(s), sans bombe : il faut tous les éliminer. " +
                 $"{WinsRequired} round(s) gagné(s) pour réussir.");
        ExpectRestart(3);
        Server.ExecuteCommand("mp_warmup_end; mp_restartgame 3");
    }

    private void RegisterBoss()
    {
        // the bosses: 500 HP at each spawn
        RegisterEventHandler<EventPlayerSpawn>((e, _) =>
        {
            if (!BossLive || e.Userid is not { IsValid: true, IsBot: true } b) return HookResult.Continue;
            var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
            if (me == null || b.TeamNum == me.TeamNum) return HookResult.Continue;
            AddTimer(0.3f, () =>
            {
                if (b is not { IsValid: true, PawnIsAlive: true } || b.PlayerPawn.Value is not { } pawn) return;
                pawn.MaxHealth = BossHealth;
                pawn.Health = BossHealth;
                Utilities.SetStateChanged(pawn, "CBaseEntity", "m_iHealth");
                Utilities.SetStateChanged(pawn, "CBaseEntity", "m_iMaxHealth");
            });
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundEnd>((e, _) =>
        {
            if (!BossLive) return HookResult.Continue;
            var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
            if (me == null || e.Winner != me.TeamNum) return HookResult.Continue;
            _bossWins++;
            if (_bossWins >= WinsRequired)
            {
                Ap.Check($"{MapItemName} - Boss Victory");
                Announce($"Boss vaincu sur {MapItemName} ! On continue (!ap pour changer).");
                CheckGoal();
                _bossWins = 0;
            }
            else
            {
                Announce($"round gagné ({_bossWins}/{WinsRequired})");
                if (Ap.SlotData.TryGetValue("round_locations", out var rl) && Convert.ToInt64(rl) == 1)
                    Ap.Check($"{MapItemName} - Boss Round {_bossWins} Won");
            }
            return HookResult.Continue;
        });
    }
}
