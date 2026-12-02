using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Achievements C (rounds without dying) and F (misc), apworld data.py ROUNDS_WITHOUT_DYING and
/// MISC_ACHIEVEMENTS. They count in every scenario but Prefire and Arms Race (rules.py ROUND_SCENARIOS
/// + Classic). Names are the apworld's location names.
public partial class ApPlugin
{
    private static readonly HashSet<string> RoundScenarios = ["Classic", "Retake", "Defense", "Survival", "Boss"];
    private bool AchievementsLive => ScenarioLive && RoundScenarios.Contains(State.CurrentScenario);

    // this round, for the human player
    private sealed class RoundLog
    {
        public readonly List<(float At, int Tick, string Weapon, bool Head, bool Smoke, bool Blind, bool NoScope)> Kills = new();
        public bool Bought, DefuseAborted, KillAfterAbort;
        public int LastBuyTick = -1;
        public bool Died;          // the player died this round (his pawn may still say alive at the round end)
        public readonly HashSet<string> PickedUp = new();      // weapons picked up (not bought) this round
    }
    private RoundLog _rl = new();
    // who is defusing (any player), and when a defuse was cut: a CT killed while defusing gets his
    // defuse aborted by the game, maybe before the death event, and his pawn no longer says IsDefusing
    private readonly HashSet<int> _defusersNow = new();
    private readonly Dictionary<int, float> _defuseCutAt = new();
    private int _roundsAlive { get => State.RoundsAlive; set { State.RoundsAlive = value; State.Save(); } }   // C
    private CounterStrikeSharp.API.Modules.Timers.Timer? _capTimer;

    /// Tests without the player (debug API "stand_in"): this bot counts as the player for the
    /// achievements C and F, the Death Link and the traps. -1 = off (always, in a real game).
    internal int StandIn = -1;
    internal bool IsP(CCSPlayerController? x) => x is { IsValid: true } && (!x.IsBot || x.Slot == StandIn);

    private CCSPlayerController? Human() =>
        Utilities.GetPlayers().FirstOrDefault(p => IsP(p));

    internal void NoteBought() { _rl.Bought = true; _rl.LastBuyTick = Server.TickCount; }     // the plugin's menu (Menus.Buy)

    private void RegisterAchievements()
    {
        RegisterEventHandler<EventRoundStart>((_, _) => { _rl = new RoundLog(); _defusersNow.Clear(); _defuseCutAt.Clear(); return HookResult.Continue; });
        RegisterEventHandler<EventBombBegindefuse>((e, _) => { if (e.Userid is { IsValid: true } d) _defusersNow.Add(d.Slot); return HookResult.Continue; });
        RegisterEventHandler<EventItemPurchase>((e, _) =>
        {
            if (IsP(e.Userid)) NoteBought();
            return HookResult.Continue;
        });
        RegisterEventHandler<EventItemPickup>((e, _) =>
        {
            // a pickup that is not a purchase (a purchase fires a pickup too, in the same frame)
            // only once the round is live: the gear given back at spawn (restore, take-back) is not taken from anyone
            if (IsP(e.Userid) && AchievementsLive && SinceLive is > 0.5f)
            {
                var item = e.Item;
                var tick = Server.TickCount;
                var log = _rl;
                // a purchase fires a pickup in the same frame: that pickup is the purchase, not a weapon taken;
                // the spawn's gear comes just before round_start, still in the last round's log: not kept
                // (a knife given at spawn made a false Friendly Firearms, test of 2026-12-01)
                Server.NextFrame(() => { if (ReferenceEquals(log, _rl) && _rl.LastBuyTick < tick) _rl.PickedUp.Add(item); });
            }
            return HookResult.Continue;
        });
        // C: rounds survived in a row
        RegisterEventHandler<EventRoundEnd>((e, _) =>
        {
            if (!AchievementsLive || Human() is not { } me) return HookResult.Continue;
            // not a round played: a restart, or bots kicked when a scenario starts (a false Win Without
            // Buying when chambior went from Boss to Classic, first real game, 2026-12-01)
            if (Server.CurrentTime < RoundEndsIgnoredUntil || e.Reason == 16) return HookResult.Continue;
            if (!_rl.Died)          // alive at the end, or killed by the bomb only (does not break it, chambior)
            {
                _roundsAlive++;
                me.PrintToChat($" {ChatColors.Green}[AP]{ChatColors.Default} série : {_roundsAlive} round(s) sans mourir");
                foreach (var n in new[] { 5, 10 })
                    if (_roundsAlive >= n) Ap.Check($"{n} Rounds Without Dying");
            }
            // F: Win Without Buying
            if (e.Winner == me.TeamNum && !_rl.Bought) Ap.Check("Win Without Buying");
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerDeath>((e, _) =>
        {
            if (!AchievementsLive) return HookResult.Continue;
            var victim = e.Userid;
            if (IsP(victim) && e.Weapon != "planted_c4")
            {
                _rl.Died = true;
                if (_roundsAlive > 0) victim!.PrintToChat($" {ChatColors.Red}[AP]{ChatColors.Default} série perdue ({_roundsAlive} round(s) sans mourir)");
                _roundsAlive = 0;
            }
            if (e.Attacker is not { IsValid: true } a || !IsP(a) || victim is not { IsValid: true } v || a.Slot == v.Slot
                || (a.TeamNum == v.TeamNum && State.CurrentScenario != "Survival")) return HookResult.Continue;
            var pawn = a.PlayerPawn.Value;
            var now = Server.CurrentTime;
            var weapon = e.Weapon;
            _rl.Kills.Add((now, Server.TickCount, weapon, e.Headshot, e.Thrusmoke, e.Attackerblind, e.Noscope));
            var k = _rl.Kills;
            if (k.Count(x => x.Smoke) >= 2) Ap.Check("Double Kill Through Smoke");
            if (k.Count(x => x.Blind) >= 2) Ap.Check("Double Kill While Blind");
            if (k.Count(x => x.NoScope) >= 2) Ap.Check("No-Scope Double Kill");
            if (k.Count(x => x.Head) >= 5) Ap.Check("Head Shred Redemption");
            if (k.Select(x => Catalog.Normalize(x.Weapon)).Distinct().Count() >= 5) Ap.Check("Variety Hour");
            if (k.Count(x => now - x.At <= 15) >= 4) Ap.Check("Ballistic");
            if (k.Count(x => x.Tick == Server.TickCount && x.Weapon == weapon) >= 2 && IsGun(weapon)) Ap.Check("Ammo Conservation");
            if (e.Penetrated > 0) Ap.Check("Wallbang");
            if (e.Attackerinair) Ap.Check("Airborne Kill");
            if (pawn != null && pawn.ActualMoveType == MoveType_t.MOVETYPE_LADDER) Ap.Check("Ladder Kill");
            if (pawn != null && pawn.Health > 0 && pawn.Health < 25) Ap.Check("Dead Man Stalking");
            // the last bullet of the magazine: the weapon in hand is empty after the shot. Read on the next
            // frame: player_death comes while the shot is processed, maybe before the game takes the bullet
            // out of the clip (a real last-bullet kill was missed, chambior 2026-12-01); a reload can't
            // start within one frame
            if (IsGun(weapon))
                Server.NextFrame(() =>
                {
                    if (!a.IsValid || a.PlayerPawn.Value?.WeaponServices?.ActiveWeapon.Value is not { } w) return;
                    var same = Catalog.Normalize(EntityOf(w)) == Catalog.Normalize("weapon_" + weapon);
                    Console.WriteLine($"[CS2AP] kill with {weapon}: {EntityOf(w)} in hand, {w.Clip1} in the clip");
                    if (same && w.Clip1 == 0) Ap.Check("Magic Bullet");
                });
            // a CT killed while he defuses
            var wasDefusing = _defusersNow.Contains(v.Slot) || v.PlayerPawn.Value is { IsDefusing: true }
                || _defuseCutAt.TryGetValue(v.Slot, out var cut) && now - cut < 0.5f;
            if (v.TeamNum == (byte)CsTeam.CounterTerrorist && a.TeamNum == (byte)CsTeam.Terrorist && wasDefusing)
                Ap.Check("Counter-Counter-Terrorist");
            // the pickup event names the loadout slot ("m4a1" for an M4A1-S, "hkp2000" for a USP-S), the
            // kill the weapon itself ("m4a1_silencer"): compared by family (a picked-up M4A1-S never counted)
            if (_rl.PickedUp.Any(x => Family(x) == Family(weapon))) Ap.Check("Friendly Firearms");
            if (_rl.PickedUp.Count > 0) Log($"kill with {weapon}, picked up this round: {string.Join(", ", _rl.PickedUp)}");
            if (_rl.DefuseAborted) _rl.KillAfterAbort = true;
            return HookResult.Continue;
        });
        RegisterEventHandler<EventBombAbortdefuse>((e, _) =>
        {
            if (e.Userid is { IsValid: true } d && _defusersNow.Remove(d.Slot)) _defuseCutAt[d.Slot] = Server.CurrentTime;
            if (AchievementsLive && IsP(e.Userid)) _rl.DefuseAborted = true;
            return HookResult.Continue;
        });
        RegisterEventHandler<EventBombDefused>((e, _) =>
        {
            if (!AchievementsLive || !IsP(e.Userid)) return HookResult.Continue;
            if (_rl.KillAfterAbort) Ap.Check("Defusus Interruptus");
            var c4 = Utilities.FindAllEntitiesByDesignerName<CPlantedC4>("planted_c4").FirstOrDefault();
            if (c4 != null && c4.C4Blow - Server.CurrentTime < 1f) Ap.Check("Last-Second Defuse");
            // how close it was, on screen, under 5 s (chambior: a defuse at 1.14 s looked like the last second)
            if (c4 != null && c4.C4Blow - Server.CurrentTime is var left and < 5f && e.Userid is { IsValid: true } who)
                who.PrintToCenter($"Défuse à {left:0.00} s de l'explosion" + (left < 1f ? " : Last-Second Defuse !" : " (il faut moins de 1 s)"));
            return HookResult.Continue;
        });
        RegisterEventHandler<EventBombPlanted>((e, _) =>
        {
            if (AchievementsLive && IsP(e.Userid) && Server.CurrentTime >= _pluginPlantUntil && SinceLive is { } t && t <= 25)
                Ap.Check("Short Fuse");
            return HookResult.Continue;
        });
        // the money cap, looked at every 2 s
        _capTimer = AddTimer(2f, () =>
        {
            if (AchievementsLive && Human()?.InGameMoneyServices is { } m && m.Account >= MaxMoney) Ap.Check("Reach the Money Cap");
        }, CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);
    }

    private static string Family(string w)
    {
        w = w.Replace("weapon_", "");
        return w switch
        {
            "m4a1_silencer" or "m4a1_silencer_off" => "m4a1",
            "usp_silencer" or "usp_silencer_off" => "hkp2000",
            "incgrenade" => "molotov",
            _ => w,
        };
    }

    private static bool IsGun(string weapon)
    {
        var w = weapon.StartsWith("weapon_") ? weapon : "weapon_" + weapon;
        return Catalog.ByEntity.TryGetValue(Catalog.Normalize(w), out var e) && e.Slot is "primary" or "secondary"
               || w is "weapon_hkp2000" or "weapon_usp_silencer_off" or "weapon_m4a1_silencer_off";
    }
}
