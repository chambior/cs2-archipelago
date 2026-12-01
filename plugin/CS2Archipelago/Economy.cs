using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// The game's foundation (brief 4.6, 4.7):
///  - money and arsenal kept from one scenario / map to the next while alive; dying loses the
///    arsenal, not the money;
///  - $800 to start, cap $10000 + $2000 per Money Cap Increase, +$100 per kill per Kill Bonus,
///    -20 % per category discount, free kevlar / helmet / kit with the progressive items;
///  - only what is unlocked can be bought: a native purchase of something locked is undone and
///    refunded (no game signature involved: nothing to repair after a CS2 update);
///  - P2000 on both sides (or a free Glock-18 / USP-S once unlocked);
///  - a weapon picked up but not unlocked is taken back at the end of the round.
public partial class ApPlugin
{
    private const string MoneyCap = "Money Cap Increase", KillBonus = "Kill Bonus",
        Armor = "Progressive Armor", Kit = "Progressive Defuse Kit";
    // after a map change or a restart: give the saved money and arsenal back (in the state: survives a reload)
    private bool _restorePending { get => State.RestorePending; set { if (State.RestorePending == value) return; State.RestorePending = value; State.Save(); } }

    internal int MaxMoney => 10000 + 2000 * State.Count(MoneyCap);
    internal int ArmorLevel => State.Count(Armor);
    internal int KitLevel => State.Count(Kit);

    internal bool Unlocked(string entity)
    {
        entity = Catalog.Normalize(entity);
        if (entity is Catalog.StartingPistol or "weapon_knife" or "weapon_knife_t" or "weapon_c4") return true;
        if (entity == Catalog.Kevlar) return ArmorLevel >= 1;
        if (entity == Catalog.KevlarHelmet) return ArmorLevel >= 2;
        if (entity == Catalog.Defuser) return KitLevel >= 1;
        return Catalog.ByEntity.TryGetValue(entity, out var e) && State.Has(e.Item);
    }

    internal int Price(Catalog.Entry e) =>
        State.Has($"{e.Category} Discount") ? (int)Math.Round(e.Price * 0.8 / 10) * 10 : e.Price;

    private void RegisterEconomy()
    {
        RegisterListener<Listeners.OnMapStart>(_ => { _restorePending = true; AddTimer(1f, ApplyDefaultPistol); AddTimer(1f, NoTeamDamageKick); AddTimer(1f, ApplyEconomyCvars); });
        NoTeamDamageKick();
        ApplyEconomyCvars();
        ApplyDefaultPistol();
        // a game restart (mp_restartgame, used by the scenarios) resets money and weapons on the game's side
        RegisterEventHandler<EventBeginNewMatch>((_, _) => { _restorePending = true; return HookResult.Continue; });
        // the halftime resets money and weapons on the game's side ($800, pistols): the economy of the
        // seed goes on, so they are given back like after a map change (chambior back to $800 at round 9)
        RegisterEventHandler<EventRoundPrestart>((_, _) =>
        {
            var rules = Utilities.GetGameRules();
            var max = ConVar.Find("mp_maxrounds")?.GetPrimitiveValue<int>() ?? 0;
            var half = ConVar.Find("mp_halftime")?.GetPrimitiveValue<bool>() ?? false;
            if (rules != null && half && max > 0 && rules.TotalRoundsPlayed == max / 2 && !rules.WarmupPeriod)
            {
                _restorePending = true;
                Log($"halftime: money ({State.Money} $) and arsenal given back");
            }
            // any other restart of the match (mp_swapteams, mp_restartgame from the console): the game
            // resets money and weapons too (chambior back to $800 after a team swap)
            if (rules != null && rules.TotalRoundsPlayed == 0 && _lastRoundsPlayed > 0 && !rules.WarmupPeriod && !_restorePending)
            {
                _restorePending = true;
                Log($"match restarted: money ({State.Money} $) and arsenal given back");
            }
            _lastRoundsPlayed = rules?.TotalRoundsPlayed ?? 0;
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            if (EconomyPaused) return HookResult.Continue;
            ApplyMoneyCap();
            ApplyDefaultPistol();
            // the money is saved here, once the round's payouts (loss bonus, win, kills) are in: saved at
            // the round end it missed them, and a restore then wiped the loss bonus (chambior respawned broke)
            // never the warmup's money (the game gives $10000 or so), never right after a restart
            if (!_restorePending && Server.CurrentTime >= RoundEndsIgnoredUntil && Utilities.GetGameRules() is { WarmupPeriod: false })
                foreach (var p in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false }))
                    if (p.InGameMoneyServices is { } m) State.Money = m.Account;
            State.Save();
            // weapons picked up but not unlocked are taken back now, in the freeze time (at the round
            // end the switch-and-drop did not go through: chambior kept a picked-up M4A4)
            AddTimer(0.5f, TakeBackLocked);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerSpawn>((e, _) =>
        {
            if (e.Userid is { IsValid: true, IsBot: false } p && !EconomyPaused)
                AddTimer(0.2f, () => OnHumanSpawn(p));
            return HookResult.Continue;
        });
        RegisterEventHandler<EventItemPurchase>((e, _) =>
        {
            if (e.Userid is { IsValid: true, IsBot: false } p)
            {
                var entity = Catalog.Normalize(e.Weapon);
                Server.NextFrame(() => OnNativePurchase(p, entity));
            }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerDeath>((e, _) =>
        {
            if (EconomyPaused) return HookResult.Continue;      // Arms Race: deaths cost nothing (brief 4.4)
            if (e.Attacker is { IsValid: true, IsBot: false } a && e.Userid is { IsValid: true } v && a.TeamNum != v.TeamNum
                && State.Count(KillBonus) > 0)
                AddMoney(a, 100 * State.Count(KillBonus));
            if (e.Userid is { IsValid: true, IsBot: false })
            {
                // dying loses weapons and equipment, never the money (brief 4.7)
                State.Arsenal.Clear();
                State.ArmorValue = 0;
                State.Helmet = false;
                State.Save();
            }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundEnd>((e, _) =>
        {
            if (EconomyPaused) return HookResult.Continue;
            // a round end of the plugin's own doing (a scenario starting: bots kicked, restart) saves nothing:
            // relaunching Classic a few times in a row put chambior back to $800 (first real game)
            if (Server.CurrentTime < RoundEndsIgnoredUntil || e.Reason == 16) return HookResult.Continue;
            var humans = Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false }).ToList();
            foreach (var p in humans) Snapshot(p, takeBackPickups: true);
            var before = humans.ToDictionary(p => p.Slot, p => p.InGameMoneyServices?.Account ?? 0);
            var winner = e.Winner;
            // the money with this round's payouts (they come a little after the event), for the halftime
            AddTimer(3f, () =>
            {
                if (_restorePending || Utilities.GetGameRules() is not { WarmupPeriod: false }) return;
                foreach (var p in humans.Where(p => p.IsValid))
                {
                    if (p.InGameMoneyServices is not { } m) continue;
                    // a T alive when the time runs out gets no loss bonus from the game: the seed's
                    // economy gives the $1200 to every round lost (chambior)
                    if (winner is 2 or 3 && p.TeamNum is 2 or 3 && p.TeamNum != winner && m.Account <= before.GetValueOrDefault(p.Slot))
                        SetMoney(p, m.Account + 1200);
                    State.Money = m.Account;
                }
                State.Save();
            });
            return HookResult.Continue;
        });
        RegisterListener<Listeners.OnMapEnd>(() =>
        {
            if (EconomyPaused) return;
            foreach (var p in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false }))
                Snapshot(p, takeBackPickups: false);
            Log($"map end: kept {State.Money} $, {string.Join(" ", State.Arsenal)}");
        });
    }

    /// Before a restart the plugin asks for (a scenario starts): the game will reset money and
    /// weapons, the next spawn gives the saved ones back. EventBeginNewMatch comes after the first
    /// round start, too late: that round start saved the game's $800 (chambior lost his money).
    internal void ExpectRestart(float delay)
    {
        _restorePending = true;
        _restoreNotBefore = Server.CurrentTime + delay;      // a spawn before the restart (team change) must not use it
    }
    private float _restoreNotBefore;
    private int _lastRoundsPlayed;

    internal void ApplyMoneyCap() => Server.ExecuteCommand($"mp_maxmoney {MaxMoney}");

    /// Kept for the callers: the native buy block is now the CanAcquire hook (BuyBlock.cs).
    internal void UpdateProhibited() { }

    /// The free starting pistol (P2000, or the Glock-18 / USP-S once unlocked and chosen).
    internal string StartPistol => Unlocked(State.StartPistol) ? State.StartPistol : Catalog.StartingPistol;

    /// The game gives a side's default pistol only if that side can buy it (P2000 as T: it gave the
    /// Glock anyway). So: the chosen pistol is the game's default on the side that has it, the other
    /// side gets none from the game and the plugin gives it at spawn (OnHumanSpawn, no take-back).
    /// Never a warning or a kick for team damage (chambior: a player banned by accident from his own
    /// server). gungnir.cfg sets it at start, but the competitive config loaded with each map resets it.
    internal void NoTeamDamageKick() =>
        Server.ExecuteCommand("mp_autokick 0; mp_td_dmgtowarn 100000; mp_td_dmgtokick 100000; mp_td_spawndmgthreshold 100000; " +
                              // no warmup ever (chambior): the competitive config of each map turns it back on
                              "mp_warmup_pausetimer 0; mp_warmuptime 1; mp_warmup_end; " +
                              // no team intro either: cut short by the warmup end, its models stayed on the map
                              "mp_team_intro_time 0");   // 0 left an endless warmup after a match end

    /// The seed's economy (chambior, 2026-11-30): $800 at the very start of the seed (GameState),
    /// a flat $1200 per round lost, nothing for a win, a plant or a defuse: the rest is kill rewards.
    internal void ApplyEconomyCvars() => Server.ExecuteCommand(string.Join("; ",
        "cash_team_loser_bonus 1200", "cash_team_loser_bonus_consecutive_rounds 0", "mp_starting_losses 0",
        "cash_team_terrorist_win_bomb 0", "cash_team_elimination_bomb_map 0", "cash_team_win_by_defusing_bomb 0",
        "cash_team_win_by_time_running_out_bomb 0", "cash_team_planted_bomb_but_defused 0",
        "cash_player_bomb_planted 0", "cash_player_bomb_defused 0",
        "cash_team_elimination_hostage_map_t 0", "cash_team_elimination_hostage_map_ct 0",
        "cash_team_win_by_hostage_rescue 0", "cash_team_win_by_time_running_out_hostage 0",
        // the game's bonus for a team with fewer players ($1000 a round: alone against 5 bots, chambior)
        "cash_team_bonus_shorthanded 0"));

    internal void ApplyDefaultPistol()
    {
        if (EconomyPaused) { Server.ExecuteCommand("mp_t_default_secondary \"\"; mp_ct_default_secondary \"\""); return; }
        // the game resolves a default pistol through the player's own loadout (weapon_hkp2000 gave
        // chambior his USP-S as CT), so only a chosen Glock / USP-S is left to the game; the P2000 is
        // given by the plugin at spawn (OnHumanSpawn)
        var t = StartPistol == "weapon_glock" ? "weapon_glock" : "\"\"";
        var ct = StartPistol == "weapon_usp_silencer" ? "weapon_usp_silencer" : "\"\"";
        Server.ExecuteCommand($"mp_t_default_secondary {t}; mp_ct_default_secondary {ct}");
    }

    internal void SetMoneyOf(CCSPlayerController p, int amount) => SetMoney(p, amount);

    private void AddMoney(CCSPlayerController p, int amount)
    {
        if (p.InGameMoneyServices is not { } m) return;
        SetMoney(p, m.Account + amount);
    }

    internal void SetMoney(CCSPlayerController p, int amount)
    {
        if (p.InGameMoneyServices is not { } m) return;
        m.Account = Math.Clamp(amount, 0, MaxMoney);        // above the cap is lost (brief, $300 filler)
        Utilities.SetStateChanged(p, "CCSPlayerController", "m_pInGameMoneyServices");
        State.Money = m.Account;
    }

    /// The CS2 entity of a weapon from its definition index: the USP-S and the P2000 share a loadout
    /// slot, so does the M4A1-S with the M4A4, and the designer name does not always tell them apart.
    internal static string EntityOf(CBasePlayerWeapon w) =>
        Catalog.ByDefIndex.TryGetValue(w.AttributeManager.Item.ItemDefinitionIndex, out var e) ? e : Catalog.Normalize(w.DesignerName);

    /// Weapons picked up but not unlocked, taken back in the freeze time. Taking one weapon out does
    /// not work in CS2 (a dropped weapon is picked up again, grenades do not drop, RemovePlayerItem
    /// crashed the client), so: the bomb is dropped at the player's feet (picked up again by walking
    /// on it), everything is removed (RemoveWeapons, native), and what is unlocked is given back.
    private void TakeBackLocked()
    {
        foreach (var p in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false, PawnIsAlive: true }))
        {
            if (p.PlayerPawn.Value is not { } pawn) continue;
            // a defuse kit picked up from a dead teammate, not unlocked: it is a flag, not a weapon
            if (KitLevel < 1 && pawn.ItemServices is { } kisv && new CCSPlayer_ItemServices(kisv.Handle) is { HasDefuser: true } items)
            {
                items.HasDefuser = false;
                Utilities.SetStateChanged(pawn, "CCSPlayerPawn", "m_pItemServices");
                p.PrintToChat($" {ChatColors.Red}[AP]{ChatColors.Default} kit ramassé mais pas débloqué : repris");
            }
            var weapons = pawn.WeaponServices?.MyWeapons.Select(h => h.Value).Where(w => w is { IsValid: true }).Select(w => w!).ToList() ?? [];
            bool Free(string e) => e.StartsWith("weapon_knife") || e == "weapon_c4";
            var locked = weapons.Select(EntityOf).Where(e => !Free(e) && !Unlocked(e)).ToList();
            if (locked.Count == 0) continue;
            var keep = weapons.Select(EntityOf).Where(e => !Free(e) && Unlocked(e)).ToList();
            if (!keep.Any(e => e == Catalog.StartingPistol || Catalog.ByEntity.TryGetValue(e, out var c) && c.Slot == "secondary"))
                keep.Add(StartPistol);         // a locked pistol (a USP-S from the loadout) is replaced
            var bomb = weapons.FirstOrDefault(w => w.DesignerName == "weapon_c4");
            var kit = KitLevel >= 1 && pawn.ItemServices is { } isv && new CCSPlayer_ItemServices(isv.Handle).HasDefuser;
            // RemoveWeapons also takes the armor (chambior lost his kevlar with a picked-up smoke)
            var armor = pawn.ArmorValue;
            var helmet = pawn.ItemServices is { } hsv && new CCSPlayer_ItemServices(hsv.Handle).HasHelmet;
            p.PrintToChat($" {ChatColors.Red}[AP]{ChatColors.Default} ramassé mais pas débloqué, repris : {string.Join(", ", locked.Select(e => e.Replace("weapon_", "")))}");
            var wait = 0f;
            if (bomb != null)
            {
                // dropped straight from the inventory ("use weapon_c4" then a drop did not go through for
                // chambior as T after the halftime: smoke kept), and not picked up again before the end
                _bombHeldBack.Add(p.Index);
                if (pawn.ItemServices is { } bsv) new CCSPlayer_ItemServices(bsv.Handle).DropActivePlayerWeapon(bomb);
                AddTimer(2f, () => _bombHeldBack.Remove(p.Index));
                wait = 0.3f;
            }
            AddTimer(wait, () =>
            {
                if (p is not { IsValid: true, PawnIsAlive: true }) return;
                if (p.PlayerPawn.Value?.WeaponServices?.MyWeapons.Any(h => h.Value?.DesignerName == "weapon_c4") == true)
                { Log("take-back: the bomb could not be dropped, left as is"); _bombHeldBack.Remove(p.Index); return; }
                p.RemoveWeapons();
                AddTimer(0.2f, () =>
                {
                    if (p is not { IsValid: true, PawnIsAlive: true }) return;
                    p.GiveNamedItem("weapon_knife");
                    foreach (var e in keep) p.GiveNamedItem(e);
                    if (kit) p.GiveNamedItem(Catalog.Defuser);
                    if (armor > 0)
                    {
                        p.GiveNamedItem(helmet ? Catalog.KevlarHelmet : Catalog.Kevlar);
                        AddTimer(0.1f, () =>
                        {
                            if (p.PlayerPawn.Value is not { } pw) return;
                            pw.ArmorValue = armor;
                            Utilities.SetStateChanged(pw, "CCSPlayerPawn", "m_ArmorValue");
                        });
                    }
                });
            });
        }
    }

    /// Money, arsenal and armor of a living player, kept for the next round / map.
    private void Snapshot(CCSPlayerController p, bool takeBackPickups)
    {
        if (!takeBackPickups && p.InGameMoneyServices is { } m) State.Money = m.Account;    // map end only
        if (p.PawnIsAlive && p.PlayerPawn.Value is { } pawn)
        {
            var held = pawn.WeaponServices?.MyWeapons.Select(h => h.Value).Where(w => w is { IsValid: true }).ToList() ?? [];
            State.Arsenal.Clear();
            foreach (var w in held)
            {
                var name = Catalog.Normalize(w!.DesignerName);
                if (name is "weapon_knife" or "weapon_knife_t" or "weapon_c4" || name.StartsWith("weapon_knife")) continue;
                if (!Unlocked(name))
                {
                    continue;     // picked up, not unlocked: not saved, taken back at the next round start
                }
                State.Arsenal.Add(name);
            }
            State.ArmorValue = pawn.ArmorValue;
            State.Helmet = pawn.ItemServices is { } isv && new CCSPlayer_ItemServices(isv.Handle).HasHelmet;
        }
        State.Save();
    }

    /// The game refunds a purchase it remembers (right click in the buy menu): forget its value.
    private void ZeroSellback(CCSPlayerPawn pawn, string entity)
    {
        if (!Catalog.DefIndex.TryGetValue(entity, out var def) || pawn.BuyServices is not { } buy) return;
        foreach (var entry in buy.SellbackPurchaseEntries)
            if (entry.DefIdx == def) entry.Cost = 0;
        Utilities.SetStateChanged(pawn, "CCSPlayerPawn", "m_pBuyServices");
    }

    private void OnHumanSpawn(CCSPlayerController p)
    {
        if (p is not { IsValid: true, PawnIsAlive: true } || p.PlayerPawn.Value is not { } pawn) return;
        ApplyMoneyCap();
        if (_restorePending && Server.CurrentTime >= _restoreNotBefore)
        {
            // a map change or a restart: money and arsenal as they were
            _restorePending = false;
            Log($"given back to {p.PlayerName}: {State.Money} $, {string.Join(" ", State.Arsenal)}{(State.ArmorValue > 0 ? State.Helmet ? " kevlar+helmet" : " kevlar" : "")}");
            SetMoney(p, State.Money);
            // only what is missing is added: never RemoveWeapons here, it destroyed the bomb the game had
            // just given (the client kept a ghost bomb: shown, not selectable, not plantable)
            var arsenal = State.Arsenal.ToList();
            var armor = State.ArmorValue > 0 ? (State.Helmet ? Catalog.KevlarHelmet : Catalog.Kevlar) : null;
            AddTimer(0.1f, () =>
            {
                if (p is not { IsValid: true, PawnIsAlive: true } || p.PlayerPawn.Value is not { } pw) return;
                var held = pw.WeaponServices?.MyWeapons.Select(h => h.Value?.DesignerName).Where(n => n != null).ToHashSet() ?? [];
                var hasPrimary = held.Any(n => Catalog.ByEntity.TryGetValue(n!, out var e) && e.Slot == "primary");
                foreach (var w in arsenal)
                {
                    if (held.Contains(w)) continue;
                    if (Catalog.ByEntity.TryGetValue(w, out var e) && e.Slot == "primary" && hasPrimary) continue;
                    p.GiveNamedItem(w);
                }
                if (armor != null && pw.ArmorValue == 0) p.GiveNamedItem(armor);
            });
            // arrived on the map chosen in the menu: its scenario starts
            if (!ScenarioLive)
            {
                if (State.CurrentScenario != "" && Server.MapName == State.CurrentMap) StartScenario();
                else StartDefaultScenario();
            }
            // the pistol and free gear a little later: never take back in the frame things were given
            AddTimer(0.5f, () => OnHumanSpawn(p));
            return;
        }
        // the starting pistol is the game's default secondary (ApplyDefaultPistol): only a player left
        // without any pistol gets one here (no take-back right after spawn: it did not go through)
        var hasSecondary = pawn.WeaponServices?.MyWeapons.Any(h => h.Value is { IsValid: true } w
            && (w.DesignerName == Catalog.StartingPistol
                || Catalog.ByEntity.TryGetValue(Catalog.Normalize(w.DesignerName), out var e) && e.Slot == "secondary")) ?? false;
        if (!hasSecondary) p.GiveNamedItem(StartPistol);
        // free equipment from the progressive items
        if (ArmorLevel >= 3 && pawn.ArmorValue < 100) p.GiveNamedItem(ArmorLevel >= 4 ? Catalog.KevlarHelmet : Catalog.Kevlar);
        else if (ArmorLevel >= 4 && pawn.ItemServices is { } isv && !new CCSPlayer_ItemServices(isv.Handle).HasHelmet)
            p.GiveNamedItem(Catalog.KevlarHelmet);
        if (KitLevel >= 2 && p.TeamNum == (byte)CsTeam.CounterTerrorist) p.GiveNamedItem(Catalog.Defuser);
    }

    /// A purchase from the native buy menu: refused if locked (item taken back, money refunded),
    /// discounted otherwise (the difference is refunded).
    private void OnNativePurchase(CCSPlayerController p, string entity)
    {
        if (p is not { IsValid: true } || p.PlayerPawn.Value is not { } pawn) return;
        int paid;
        if (entity is Catalog.Kevlar or Catalog.KevlarHelmet or Catalog.Defuser)
            paid = entity switch { Catalog.Kevlar => Catalog.KevlarPrice, Catalog.Defuser => Catalog.KitPrice, _ => Catalog.KevlarPrice + Catalog.HelmetPrice };
        else if (Catalog.ByEntity.TryGetValue(entity, out var e)) paid = e.Price;
        else return;

        if (entity == Catalog.KevlarHelmet && ArmorLevel == 1)
        {
            // kevlar unlocked, helmet not yet: keep the kevlar, take the helmet back
            if (pawn.ItemServices is { } isv1) new CCSPlayer_ItemServices(isv1.Handle).HasHelmet = false;
            // what is kept is the kevlar: its sell-back is worth the kevlar only
            if (Catalog.DefIndex.TryGetValue(Catalog.KevlarHelmet, out var suit) && pawn.BuyServices is { } bs)
                foreach (var entry in bs.SellbackPurchaseEntries) if (entry.DefIdx == suit) entry.Cost = Catalog.KevlarPrice;
            AddMoney(p, Catalog.HelmetPrice);
            p.PrintToChat($" {ChatColors.Red}[AP]{ChatColors.Default} casque pas encore débloqué : casque remboursé");
            return;
        }
        if (!Unlocked(entity))
        {
            if (entity == Catalog.Kevlar || entity == Catalog.KevlarHelmet)
            {
                // armor does not go through CanAcquire: taken back here, its sell-back value set to 0
                // in the game's purchase history, and refunded once by us
                pawn.ArmorValue = 0;
                Utilities.SetStateChanged(pawn, "CCSPlayerPawn", "m_ArmorValue");
                if (pawn.ItemServices is { } isv) new CCSPlayer_ItemServices(isv.Handle).HasHelmet = false;
                ZeroSellback(pawn, entity);
                AddMoney(p, paid);
                p.PrintToChat($" {ChatColors.Red}[AP]{ChatColors.Default} armure pas encore débloquée : remboursée");
                return;
            }
            else
            {
                TakeWeapon(p, entity);
            }
            // no refund of our own: the game's sell-back (right click in the buy menu) refunds it
            p.PrintToChat($" {ChatColors.Red}[AP]{ChatColors.Default} pas encore débloqué ({entity.Replace("weapon_", "").Replace("item_", "")}) : revends-le dans le menu d'achat");
            return;
        }
        if (Catalog.ByEntity.TryGetValue(entity, out var bought) && Price(bought) < paid) AddMoney(p, paid - Price(bought));
    }
}
