using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Entities.Constants;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Scenarios (brief 4.4), started from the menu once the chosen map is loaded. The server never
/// changes game_type / game_mode: every scenario is competitive (0/1) driven by cvars and the plugin.
public partial class ApPlugin
{
    internal bool ScenarioLive;              // a scenario round is being played (not the hub)
    // sides to check once the restarted game is up: the game sometimes swaps the whole teams on a
    // restart (seen: player and bots on the opposite sides, one warmup bot left over)
    private (CsTeam Player, int Enemies, int Allies)? _teamsToEnforce;

    private void EnforceTeams()
    {
        if (_teamsToEnforce is not { } want) return;
        _teamsToEnforce = null;
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
        if (me == null) return;
        var enemy = want.Player == CsTeam.Terrorist ? CsTeam.CounterTerrorist : CsTeam.Terrorist;
        var changed = false;
        if (me.TeamNum != (byte)want.Player) { me.SwitchTeam(want.Player); changed = true; }
        var bots = Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: true }).ToList();
        // the first `Enemies` bots on the enemy side, the next `Allies` with the player, the rest kicked
        for (var i = 0; i < bots.Count; i++)
        {
            var b = bots[i];
            if (i >= want.Enemies + want.Allies) { Server.ExecuteCommand($"bot_kick \"{b.PlayerName}\""); changed = true; continue; }
            var side = i < want.Enemies ? enemy : want.Player;
            if (b.TeamNum != (byte)side) { b.SwitchTeam(side); changed = true; }
        }
        Server.ExecuteCommand($"bot_quota {want.Enemies + want.Allies}");
        if (changed)
        {
            Log("teams fixed after the restart");
            RoundEndsIgnoredUntil = Server.CurrentTime + 5;
            ExpectRestart(1);
            Server.ExecuteCommand("mp_restartgame 1");     // everyone respawns on the right side
        }
    }

    /// Before each round (prestart, nobody spawned yet): `enemies` bots facing the player, `allies` with
    /// him, whatever side he is on (halftime). The bot quota manager rebalances the teams when the
    /// player reconnects (seen: 4 against 4 instead of 5 against 3).
    private void BalanceBots(int enemies, int allies)
    {
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
        if (me == null || me.TeamNum is not ((byte)CsTeam.Terrorist or (byte)CsTeam.CounterTerrorist)) return;
        var mine = (CsTeam)me.TeamNum;
        var other = mine == CsTeam.Terrorist ? CsTeam.CounterTerrorist : CsTeam.Terrorist;
        var bots = Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: true }).ToList();
        var foes = bots.Where(b => b.TeamNum == (byte)other).ToList();
        var friends = bots.Where(b => b.TeamNum == (byte)mine).ToList();
        var moved = 0;
        while (foes.Count < enemies && friends.Count > allies) { var b = friends[^1]; friends.RemoveAt(friends.Count - 1); b.SwitchTeam(other); foes.Add(b); moved++; }
        while (friends.Count < allies && foes.Count > enemies) { var b = foes[^1]; foes.RemoveAt(foes.Count - 1); b.SwitchTeam(mine); friends.Add(b); moved++; }
        foreach (var b in foes.Skip(enemies).Concat(friends.Skip(allies))) { Server.ExecuteCommand($"bot_kick \"{b.PlayerName}\""); moved++; }
        var add = Math.Max(0, enemies - foes.Count);
        var addOwn = Math.Max(0, allies - friends.Count);
        // bots the quota manager adds by itself join the enemy side (with "any" they joined the smaller
        // team, the player's: 3 allies and 1 enemy in Retake, first real seed); allies come from bot_add_<side>
        // (only without allies: the quota manager kicks the bots that do not fit bot_join_team, NOTES.md)
        var cmds = new List<string> { "bot_quota_mode normal", $"bot_join_team {(allies > 0 ? "any" : other == CsTeam.Terrorist ? "t" : "ct")}" };
        for (var i = 0; i < add; i++) cmds.Add(other == CsTeam.Terrorist ? "bot_add_t" : "bot_add_ct");
        for (var i = 0; i < addOwn; i++) cmds.Add(mine == CsTeam.Terrorist ? "bot_add_t" : "bot_add_ct");
        // the quota last: each bot_add raises it by one (an allied bot received made 2 allies, first real game)
        cmds.Add($"bot_quota {enemies + allies}");
        Server.ExecuteCommand(string.Join("; ", cmds));
        if (moved + add + addOwn > 0) Log($"bots rebalanced: {enemies} enemies, {allies} allies ({moved} moved/kicked, {add + addOwn} added)");
    }

    /// No free mode (chambior): a player arriving with no scenario chosen gets one on this map,
    /// Classic if unlocked, else Prefire; nothing playable = the menu says what to unlock.
    internal void StartDefaultScenario()
    {
        var map = MapItemName;
        foreach (var sc in new[] { "Classic", "Retake", "Prefire", "Defense", "Survival", "Boss", "Arms Race" })
            if (State.Has(map) && ScenarioUnlocked(map, sc))
            {
                State.CurrentMap = Server.MapName;
                State.CurrentScenario = sc;
                State.Save();
                StartScenario();
                return;
            }
        Announce("aucun scénario jouable ici : !ap pour choisir une map et un scénario débloqués");
    }

    /// Until then, a round end is the plugin's doing (bots kicked, game restarted when a scenario
    /// starts: the side left alone "wins"), not a round played: the achievements ignore it.
    internal float RoundEndsIgnoredUntil;

    internal void StartScenario()
    {
        RoundEndsIgnoredUntil = Server.CurrentTime + 8;
        if (State.CurrentScenario != "Survival") LeaveSurvivalSettings();
        if (State.CurrentScenario != "Arms Race") LeaveArmsRaceSettings();
        switch (State.CurrentScenario)
        {
            case "Classic": StartClassic(); break;
            case "Prefire": StartPrefire(); break;
            case "Defense": StartDefense(); break;
            case "Survival": StartSurvival(); break;
            case "Boss": StartBoss(); break;
            case "Arms Race": StartArmsRace(); break;
            case "Retake": StartRetake(); break;
            default:
                Announce($"scénario {State.CurrentScenario} : pas encore codé, la map est prête");
                break;
        }
    }

    private string MapItemName => Catalog.Maps.FirstOrDefault(m => m.Code == Server.MapName).Name ?? Server.MapName;

    private long SlotInt(string key, long fallback) =>
        Ap.SlotData.TryGetValue(key, out var v) && v != null && long.TryParse(v.ToString(), out var n) ? n : fallback;

    /// Number of allied bots: one per Allied Bot item (max 4), unless switched off in the menu or in the YAML.
    internal int AlliedBots => State.AlliesEnabled && SlotInt("allied_bots", 1) == 1 ? Math.Min(4, State.Count("Allied Bot")) : 0;

    /// Bots: kicked, then `enemies` on the enemy team and `allies` on the player's, at the chosen difficulty.
    private void SetupBots(CsTeam playerTeam, int enemies, int allies)
    {
        var enemy = playerTeam == CsTeam.Terrorist ? "ct" : "t";
        var own = playerTeam == CsTeam.Terrorist ? "t" : "ct";
        var cmds = new List<string> { "bot_kick", "bot_quota_mode normal", $"bot_join_team {(allies > 0 ? "any" : enemy)}", $"bot_difficulty {State.BotDifficulty}", "bot_quota 0" };
        for (var i = 0; i < enemies; i++) cmds.Add($"bot_add_{enemy}");
        for (var i = 0; i < allies; i++) cmds.Add($"bot_add_{own}");
        Server.ExecuteCommand(string.Join("; ", cmds));
    }

    // ---------------------------------------------------------------- Classic

    /// Classic (brief 4.4): bomb match against 5 bots, MR8 by default (YAML classic_format), native
    /// halftime side switch, a draw is a loss (no overtime). Bots get $6000 every round.
    private void StartClassic()
    {
        var mr = (int)SlotInt("classic_format", 8);
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
        if (me == null) return;
        // the scenario decides the player's side, not the player: drawn at random for each match, then the
        // native halftime switch (chambior, first real game: always T made the CT-only jumps a long wait;
        // relaunching Classic from the menu draws again)
        var team = _rng.Next(2) == 0 ? CsTeam.Terrorist : CsTeam.CounterTerrorist;
        if (me.TeamNum != (byte)team) me.ChangeTeam(team);
        Server.ExecuteCommand(string.Join("; ",
            "sv_cheats 0", "sv_infinite_ammo 0", "sv_showimpacts 0", "mp_respawn_on_death_t 0", "mp_respawn_on_death_ct 0",
            "mp_buy_anywhere 0", "mp_buytime 20", "mp_freezetime 15", "mp_roundtime 1.92", "mp_roundtime_defuse 1.92", "mp_c4timer 40",
            "mp_ignore_round_win_conditions 0", "mp_give_player_c4 1", "mp_limitteams 0", "mp_autoteambalance 0",
            $"mp_maxrounds {2 * mr}", "mp_halftime 1", "mp_match_can_clinch 1", "mp_overtime_enable 0",
            "mp_match_end_restart 0", "mp_match_end_changelevel 0", "mp_warmuptime 0"));
        NoTeamDamageKick();
        ApplyEconomyCvars();
        SetupBots(team, 5, AlliedBots);
        ScenarioLive = true;
        _teamsToEnforce = (team, 5, AlliedBots);
        Announce($"Classique sur {MapItemName} : tu commences {(team == CsTeam.Terrorist ? "T" : "CT")}, MR{mr}, 5 bots {DifficultyName}, {AlliedBots} allié(s). Égalité = perdu.");
        ExpectRestart(3);
        Server.ExecuteCommand("mp_warmup_end; mp_restartgame 3");
    }

    /// A player (re)joining a scenario in progress goes to his side: the one with fewer bots (the
    /// enemies are 5, the allies at most 4), whatever the halftime did meanwhile.
    private void PlaceReturningPlayer(CCSPlayerController p)
    {
        var bots = Utilities.GetPlayers().Where(b => b is { IsValid: true, IsBot: true }).ToList();
        var t = bots.Count(b => b.TeamNum == (byte)CsTeam.Terrorist);
        var ct = bots.Count(b => b.TeamNum == (byte)CsTeam.CounterTerrorist);
        var side = t <= ct ? CsTeam.Terrorist : CsTeam.CounterTerrorist;
        p.ChangeTeam(side);
        Log($"{p.PlayerName} back in the scenario, on the {side} side");
    }

    /// Set by a map change towards the chosen map: its scenario starts once the player is back in.
    private bool _startOnArrival, _humanInGame;

    private void RegisterScenarios()
    {
        // a map change ends the scenario of the old map. Before, ScenarioLive stayed true: on the new map
        // the player was "put back" in a scenario never started (spectator, a frozen bot per side), his
        // money and arsenal given back at that spawn and then overwritten by the game's $800 at the next
        // round start; relaunching from the menu then gave back $800 and nothing (chambior, 2026-12-01).
        // A Boss "won" at once on arrival came from the same stale flag.
        RegisterListener<Listeners.OnMapStart>(map =>
        {
            ScenarioLive = false;
            _humanInGame = false;
            _startOnArrival = State.CurrentScenario != "" && map == State.CurrentMap;
        });
        // the client reconnects at a map change: in the game again once fully loaded on the new map
        RegisterEventHandler<EventPlayerConnectFull>((e, _) =>
        {
            if (e.Userid is { IsValid: true, IsBot: false }) _humanInGame = true;
            return HookResult.Continue;
        });
        // never the team menu during a scenario (chambior: the match end sent him to it): put back at once
        AddTimer(1f, () =>
        {
            if (!ScenarioLive)
            {
                // arrived on the chosen map: its scenario starts (side, bots, restart, money and arsenal
                // given back after the restart) as soon as the player is fully in the game
                if (_startOnArrival && _humanInGame)
                {
                    _startOnArrival = false;
                    Log($"arrived on {Server.MapName}: {State.CurrentScenario} starts (money {State.Money} $, arsenal {string.Join(" ", State.Arsenal)})");
                    StartScenario();
                }
                return;
            }
            foreach (var p in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false } && p.TeamNum < (byte)CsTeam.Terrorist))
                PlaceReturningPlayer(p);
        }, CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);
        // a reconnection during a scenario: put back on his side (the team menu is blocked)
        RegisterEventHandler<EventPlayerConnectFull>((e, _) =>
        {
            if (ScenarioLive && e.Userid is { IsValid: true, IsBot: false } p)
                AddTimer(1f, () => { if (p.IsValid && p.TeamNum < (byte)CsTeam.Terrorist) PlaceReturningPlayer(p); });
            return HookResult.Continue;
        });
        // no team change by the player during a scenario (the scenario places him)
        AddCommandListener("jointeam", (p, _) =>
        {
            if (!ScenarioLive || p is not { IsValid: true, IsBot: false }) return HookResult.Continue;
            if (p.TeamNum < (byte)CsTeam.Terrorist) { PlaceReturningPlayer(p); return HookResult.Handled; }
            p.PrintToChat($" {ChatColors.Red}[AP]{ChatColors.Default} c'est le scénario qui choisit ton équipe");
            return HookResult.Handled;
        });
        // bots: $6000 of gear every round (brief 4.4). Setting their money is too late (they decide
        // their buy at the start of the freeze time with the game's money): the plugin buys for them.
        // no money of their own: they would buy on top of the gear the plugin gives them
        RegisterEventHandler<EventRoundPrestart>((_, _) =>
        {
            if (BombRoundsLive) { BalanceBots(EnemyBots, AlliedBots); ZeroBotMoney(); }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            if (BombRoundsLive) { ZeroBotMoney(); AddTimer(1f, EquipBots); if (State.CurrentScenario == "Classic") AddTimer(1.5f, BombToPlayer); }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            if (_teamsToEnforce != null) AddTimer(0.5f, EnforceTeams);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundFreezeEnd>((_, _) =>
        {
            if (ScenarioLive) _rounds.Clear();
            return HookResult.Continue;
        });
        // end of the match: won only with more rounds than the enemy (a draw is a loss)
        RegisterEventHandler<EventCsWinPanelMatch>((_, _) =>
        {
            if (!ScenarioLive || State.CurrentScenario != "Classic") return HookResult.Continue;
            ScenarioLive = false;
            var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
            var teams = Utilities.FindAllEntitiesByDesignerName<CCSTeam>("cs_team_manager").ToList();
            var mine = teams.FirstOrDefault(t => me != null && t.TeamNum == me.TeamNum)?.Score ?? 0;
            var theirs = teams.FirstOrDefault(t => me != null && t.TeamNum is 2 or 3 && t.TeamNum != me.TeamNum)?.Score ?? 0;
            if (mine > theirs)
            {
                Ap.Check($"{MapItemName} - Classic Victory");
                Announce($"Classique gagné {mine}-{theirs} sur {MapItemName} !");
                CheckGoal();
            }
            else Announce($"Classique perdu {mine}-{theirs}{(mine == theirs ? " (égalité = perdu)" : "")}.");
            // never back to a free mode (chambior: it would serve to farm achievements): a new match
            Announce("nouveau match dans 10 s (!ap pour changer de map ou de scénario)");
            AddTimer(10f, () => { if (!ScenarioLive && State.CurrentScenario == "Classic") StartScenario(); });
            return HookResult.Continue;
        });
    }

    private readonly Random _rng = new();

    private void ZeroBotMoney()
    {
        foreach (var b in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: true }))
            if (b.InGameMoneyServices is { } m)
            {
                m.Account = 0;
                Utilities.SetStateChanged(b, "CCSPlayerController", "m_pInGameMoneyServices");
            }
    }

    /// A buy for every living bot ($6000 enemies, $3000 allies): kevlar + helmet, a rifle for its side
    /// (sometimes the AWP; Galil / FAMAS when the budget is short),
    /// grenades, a kit for CTs; what is left stays as money.
    private void EquipBots()
    {
        Server.ExecuteCommand($"bot_difficulty {State.BotDifficulty}");
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
        foreach (var b in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: true, PawnIsAlive: true }))
            // enemies $6000, allied bots $3000 (chambior)
            EquipBot(b, me != null && b.TeamNum == me.TeamNum ? 3000 : 6000);
    }

    /// A bot's gear for `budget` dollars, the plugin buying for it (bots decide their own buy before
    /// the plugin's money arrives): what it still holds counts, only what is missing is given.
    internal void EquipBot(CCSPlayerController b, int budget, bool smokes = true)
    {
        if (b is not { IsValid: true, PawnIsAlive: true }) return;
        {
            var ct = b.TeamNum == (byte)CsTeam.CounterTerrorist;
            // what a surviving bot still holds counts: only what is missing is given
            var held = b.PlayerPawn.Value?.WeaponServices?.MyWeapons.Select(h => h.Value?.DesignerName).Where(n => n != null).ToHashSet() ?? [];
            var hasPrimary = held.Any(n => Catalog.ByEntity.TryGetValue(n!, out var e) && e.Slot == "primary");
            var armored = (b.PlayerPawn.Value?.ArmorValue ?? 0) > 0;
            void Give(string item, int price)
            {
                if (budget < price || held.Contains(item)) return;
                if (Catalog.ByEntity.TryGetValue(item, out var e) && e.Slot == "primary" && hasPrimary) return;
                if (item == Catalog.KevlarHelmet && armored) return;
                b.GiveNamedItem(item);
                budget -= price;
                if (Catalog.ByEntity.TryGetValue(item, out var g) && g.Slot == "primary") hasPrimary = true;
            }
            // no default pistol from the game on the side the player's pistol is not from (ApplyDefaultPistol)
            if (!held.Any(n => n == Catalog.StartingPistol || Catalog.ByEntity.TryGetValue(n!, out var e) && e.Slot == "secondary"))
                b.GiveNamedItem(ct ? Catalog.StartingPistol : "weapon_glock");
            Give(Catalog.KevlarHelmet, Catalog.KevlarPrice + Catalog.HelmetPrice);
            var roll = _rng.Next(10);
            if (budget < 2700) Give(ct ? "weapon_famas" : "weapon_galilar", ct ? 2050 : 1800);
            else if (roll == 0) Give("weapon_awp", 4750);
            else if (ct) Give(roll < 5 ? "weapon_m4a1_silencer" : "weapon_m4a1", roll < 5 ? 2900 : 3100);
            else Give("weapon_ak47", 2700);
            if (ct) Give(Catalog.Defuser, Catalog.KitPrice);
            if (smokes) Give("weapon_smokegrenade", 300);
            Give("weapon_flashbang", 200);
            Give(ct ? "weapon_incgrenade" : "weapon_molotov", ct ? 500 : 400);
            Give("weapon_hegrenade", 300);
            b.ExecuteClientCommandFromServer("slot1");
        }
    }

    /// With allied bots the bomb is always the player's (chambior): taken from the bot that got it.
    private void BombToPlayer()
    {
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false, PawnIsAlive: true });
        if (me == null || me.TeamNum != (byte)CsTeam.Terrorist) return;
        if (me.PlayerPawn.Value?.WeaponServices?.MyWeapons.Any(h => h.Value?.DesignerName == "weapon_c4") == true) return;
        var carrier = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: true, PawnIsAlive: true }
            && p.PlayerPawn.Value?.WeaponServices?.MyWeapons.Any(h => h.Value?.DesignerName == "weapon_c4") == true);
        if (carrier == null) return;
        // dropped where the bot stands, in the T spawn next to the player, who picks it up: a bomb
        // given with GiveNamedItem is fake (HUD only), and a bomb teleported to the player could not
        // be picked up. Bots leave a dropped bomb to a human teammate (bot_defer_to_human_items 1).
        Server.ExecuteCommand("bot_defer_to_human_items 1");
        carrier.ExecuteClientCommandFromServer("use weapon_c4");
        AddTimer(0.1f, () =>
        {
            if (carrier is not { IsValid: true, PawnIsAlive: true }) return;
            if (carrier.PlayerPawn.Value?.WeaponServices?.ActiveWeapon.Value?.DesignerName == "weapon_c4") carrier.DropActiveWeapon();
            me.PrintToChat($" {ChatColors.Yellow}[AP]{ChatColors.Default} la bombe est au sol près de {carrier.PlayerName} : ramasse-la");
        });
    }

    /// Goal (brief 4.2): Classic won on every map of the seed.
    private void CheckGoal()
    {
        var maps = SeedMapNames();
        if (maps.Count > 0 && maps.All(m => State.Checked.Contains($"{m} - Classic Victory")))
        {
            Ap.GoalAchieved();
            Announce("OBJECTIF ATTEINT : Classique gagné sur toutes les maps !");
        }
    }

    internal List<string> SeedMapNames() =>
        Ap.SlotData.TryGetValue("map_names", out var v) && v is Newtonsoft.Json.Linq.JArray a ? a.Select(x => x.ToString()).ToList() : [];

    /// Debug: end the round now, won or lost by the player's team.
    internal void ForceRound(bool win)
    {
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
        var t = me?.TeamNum == (byte)CsTeam.CounterTerrorist;
        var ctWins = win ? t : !t;
        Utilities.GetGameRules()?.TerminateRound(3f, ctWins ? RoundEndReason.CTsWin : RoundEndReason.TerroristsWin);
    }
}
