using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Arms Race (brief 4.4): the native ladder and rules, rebuilt in the plugin on the competitive mode.
/// The ladder is the game's own (gamemodes.txt, "gungameprogressive" / weaponprogression_t and _ct):
/// 20 weapons, 2 kills each, then the knife, 1 kill. Respawn on death, random spawns (the Survival
/// placement), kevlar + helmet free, infinite reserve ammo, no buying. The bots climb the ladder too;
/// the first one to make the knife kill wins the match.
/// Out of the economy (brief 4.4): the player's money and arsenal are left aside (EconomyPaused) and
/// are back when another scenario starts; deaths cost nothing. Free on every unlocked map (4.6),
/// no allied bots (4.5). Locations: reaching the knife ("Golden Knife") and winning.
public partial class ApPlugin
{
    private static readonly string[] Ladder =
    [
        "weapon_bizon", "weapon_ump45", "weapon_p90", "weapon_nova", "weapon_mag7", "weapon_xm1014", "weapon_sawedoff",
        "weapon_galilar", "weapon_ak47", "weapon_m4a1", "weapon_sg556", "weapon_aug", "weapon_awp", "weapon_scar20",
        "weapon_negev", "weapon_tec9", "weapon_p250", "weapon_deagle", "weapon_fiveseven", "weapon_elite", "weapon_knife",
    ];
    private const int ArmsRaceBots = 7, KillsPerLevel = 2;
    private readonly Dictionary<int, (int Level, int Kills)> _ar = new();     // per slot
    private bool _arOver;

    private bool ArmsRaceLive => ScenarioLive && State.CurrentScenario == "Arms Race";
    /// The seed's economy is set aside during Arms Race (Economy.cs handlers return early).
    private bool EconomyPaused => ArmsRaceLive;

    private void StartArmsRace(bool resume = false) => EnsureDeathmatchSpawns(() => StartArmsRaceNow(resume));

    private void StartArmsRaceNow(bool resume)
    {
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
        if (me == null) return;
        // what the player holds now is kept for after (the round end snapshot will not run)
        if (!resume && !ArmsRaceLive) Snapshot(me, takeBackPickups: false);
        if (me.TeamNum != (byte)CsTeam.Terrorist) me.ChangeTeam(CsTeam.Terrorist);
        LeaveSurvivalSettings();
        Server.ExecuteCommand(string.Join("; ",
            "sv_cheats 0", "mp_ignore_round_win_conditions 1", "mp_respawn_on_death_t 1", "mp_respawn_on_death_ct 1",
            "mp_respawn_immunitytime 2", "mp_freezetime 3", "mp_buytime 0", "mp_buy_anywhere 0", "mp_roundtime 60",
            "mp_roundtime_defuse 60", "mp_give_player_c4 0", "mp_maxrounds 99", "mp_halftime 0", "mp_match_can_clinch 0",
            "mp_warmuptime 0", "mp_limitteams 0", "mp_autoteambalance 0", "sv_infinite_ammo 2", "mp_free_armor 2",
            "mp_death_drop_gun 0", "mp_death_drop_grenade 0", "mp_death_drop_defuser 0", "mp_death_drop_taser 0",
            "mp_death_drop_healthshot 0", "mp_t_default_secondary \"\"", "mp_ct_default_secondary \"\"",
            "bot_stop 0", "bot_dont_shoot 0", $"bot_difficulty {State.BotDifficulty}"));
        NoTeamDamageKick();
        ScenarioLive = true;
        if (resume) return;
        _ar.Clear();
        _arOver = false;
        _svSpawns = new();
        Server.ExecuteCommand($"bot_kick; bot_quota_mode normal; bot_join_team ct; bot_quota {ArmsRaceBots}");
        Announce($"Course à l'armement sur {MapItemName} : {Ladder.Length - 1} armes, {KillsPerLevel} kills chacune, puis un kill au couteau. " +
                 $"{ArmsRaceBots} bots qui montent aussi. Hors économie : ton argent et tes armes sont mis de côté.");
        Server.ExecuteCommand("mp_warmup_end; mp_restartgame 2");
    }

    /// Leaving Arms Race: back to the normal settings it changed (the next scenario restarts the
    /// game, its spawn gives the money and the arsenal back).
    private void LeaveArmsRaceSettings() =>
        Server.ExecuteCommand("sv_infinite_ammo 0; mp_free_armor 0; mp_death_drop_gun 1; mp_death_drop_grenade 2; " +
                              "mp_death_drop_defuser 1; mp_death_drop_taser 1; mp_death_drop_healthshot 1");

    private string LevelName(int level) => Ladder[level] == "weapon_knife" ? "couteau"
        : Catalog.ByEntity.TryGetValue(Ladder[level], out var e) ? e.Item : Ladder[level].Replace("weapon_", "");

    /// Everything removed (no bomb in this mode: RemoveWeapons is safe), then the knife and the level's weapon.
    private void GiveLevel(CCSPlayerController p)
    {
        if (p is not { IsValid: true, PawnIsAlive: true }) return;
        var level = _ar.GetValueOrDefault(p.Slot).Level;
        p.RemoveWeapons();
        AddTimer(0.1f, () =>
        {
            if (p is not { IsValid: true, PawnIsAlive: true }) return;
            p.GiveNamedItem("weapon_knife");
            if (Ladder[level] != "weapon_knife") p.GiveNamedItem(Ladder[level]);
            // armor only as unlocked (chambior): kevlar with Progressive Armor 1, the helmet with 2; given
            // again at each level up (RemoveWeapons takes the armor too). Bots: kevlar + helmet.
            var armor = p.IsBot || ArmorLevel >= 2 ? Catalog.KevlarHelmet : ArmorLevel >= 1 ? Catalog.Kevlar : null;
            if (armor != null) p.GiveNamedItem(armor);
            AddTimer(0.1f, () => { if (p.IsValid) p.ExecuteClientCommandFromServer(Ladder[level] == "weapon_knife" ? "slot3" : "slot1"); });
        });
    }

    private void RegisterArmsRace()
    {
        RegisterEventHandler<EventPlayerSpawn>((e, _) =>
        {
            if (!ArmsRaceLive || e.Userid is not { IsValid: true } p) return HookResult.Continue;
            if (_svSpawns.Count == 0) LoadSurvivalSpawns();
            PlaceSurvivor(p);
            // with the armor the player has unlocked (mp_free_armor does nothing outside the native mode)
            AddTimer(0.4f, () => GiveLevel(p));
            if (!p.IsBot) AddTimer(0.5f, () => { if (p.IsValid) p.PrintToCenter($"niveau {_ar.GetValueOrDefault(p.Slot).Level + 1}/{Ladder.Length} : {LevelName(_ar.GetValueOrDefault(p.Slot).Level)}"); });
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerDeath>((e, _) =>
        {
            if (!ArmsRaceLive || _arOver) return HookResult.Continue;
            if (e.Attacker is not { IsValid: true } a || e.Userid is not { IsValid: true } v || a.Slot == v.Slot || a.TeamNum == v.TeamNum)
                return HookResult.Continue;
            var (level, kills) = _ar.GetValueOrDefault(a.Slot);
            if (Ladder[level] == "weapon_knife")
            {
                if (!e.Weapon.StartsWith("knife") && e.Weapon != "bayonet") return HookResult.Continue;
                ArmsRaceWon(a);
                return HookResult.Continue;
            }
            kills++;
            if (kills < KillsPerLevel) { _ar[a.Slot] = (level, kills); return HookResult.Continue; }
            level++;
            _ar[a.Slot] = (level, 0);
            if (!a.IsBot)
            {
                a.PrintToCenter($"niveau {level + 1}/{Ladder.Length} : {LevelName(level)}");
                if (Ladder[level] == "weapon_knife")
                {
                    Ap.Check($"{MapItemName} - Arms Race Golden Knife");
                    Announce("couteau atteint : un kill au couteau pour gagner !");
                }
            }
            else if (Ladder[level] == "weapon_knife") Announce($"{a.PlayerName} est au couteau !");
            AddTimer(0.1f, () => GiveLevel(a));
            return HookResult.Continue;
        });
    }

    private void ArmsRaceWon(CCSPlayerController winner)
    {
        _arOver = true;
        if (!winner.IsBot)
        {
            Ap.Check($"{MapItemName} - Arms Race Victory");
            Announce($"Course à l'armement gagnée sur {MapItemName} ! Nouvelle course dans 5 s (!ap pour changer).");
            CheckGoal();
        }
        else Announce($"{winner.PlayerName} a gagné la course. Nouvelle course dans 5 s.");
        Utilities.GetGameRules()?.TerminateRound(3f, winner.TeamNum == (byte)CsTeam.Terrorist
            ? CounterStrikeSharp.API.Modules.Entities.Constants.RoundEndReason.TerroristsWin
            : CounterStrikeSharp.API.Modules.Entities.Constants.RoundEndReason.CTsWin);
        AddTimer(5f, () => { if (State.CurrentScenario == "Arms Race" && Server.MapName == State.CurrentMap) StartArmsRace(); });
    }
}
