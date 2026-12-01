using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Fillers and traps (brief 4.8, apworld data.py FILLERS / TRAPS): what they do when received.
///   Fillers, for the living player in a scenario, lost otherwise (brief): Free Healthshot, Instant
///   Reload (magazines full), Free Grenades (HE, flash, smoke, molotov/incendiary), Free Defuse Kit
///   (CT), $300 (above the cap is lost).
///   Traps, now during a live round, else 30 s into the next one: Molotov Trap (burns him like standing in a molotov),
///   Weapon Drop Trap (the weapon in hand falls), Flashbang Trap (blinded as by a flash in the face),
///   Two-Bullet Magazine Trap (2 bullets left in the weapon in hand).
public partial class ApPlugin
{
    private readonly List<string> _pendingTraps = new();

    internal static bool IsTrap(string item) => item.EndsWith(" Trap");

    private static string TrapLabel(string item) => item switch
    {
        "Molotov Trap" => "tu brûles (molotov) !",
        "Weapon Drop Trap" => "ton arme t'échappe !",
        "Flashbang Trap" => "flash !",
        "Two-Bullet Magazine Trap" => "plus que 2 balles dans le chargeur !",
        _ => item,
    };

    /// The effect of an item received (ReceiveItem), on the human player.
    internal void ApplyItemEffect(string item)
    {
        var me = Utilities.GetPlayers().FirstOrDefault(p => IsP(p));
        if (IsTrap(item))
        {
            // during a live round: now; between two rounds (dead, round over, freeze time): 30 s into the
            // next round (chambior, first real game)
            if (me is { PawnIsAlive: true } && ScenarioLive && SinceLive != null && !_roundOver) ApplyEffect(me, item);
            else { _pendingTraps.Add(item); Log($"trap {item} for 30 s into the next round"); }
            return;
        }
        if (item is not ("Free Healthshot" or "Instant Reload" or "Free Grenades" or "Free Defuse Kit" or "$300")) return;
        if (me is not { PawnIsAlive: true } || !ScenarioLive)
        {
            Announce($"{item} reçu hors round : perdu");
            return;
        }
        ApplyEffect(me, item);
    }

    /// One effect on one player (also used by the debug API on a bot, to test without the player).
    internal void ApplyEffect(CCSPlayerController p, string item)
    {
        if (p is not { IsValid: true, PawnIsAlive: true } || p.PlayerPawn.Value is not { } pawn) return;
        var ct = p.TeamNum == (byte)CsTeam.CounterTerrorist;
        switch (item)
        {
            case "Free Healthshot":
                p.GiveNamedItem("weapon_healthshot");
                break;
            case "Instant Reload":
                foreach (var w0 in pawn.WeaponServices?.MyWeapons.Select(h => h.Value).ToList() ?? [])
                    if (w0 is { IsValid: true } w && w.VData is { } vd && vd.MaxClip1 > 0)
                    {
                        w.Clip1 = vd.MaxClip1;
                        Utilities.SetStateChanged(w, "CBasePlayerWeapon", "m_iClip1");
                    }
                break;
            case "Free Grenades":
                foreach (var g in new[] { "weapon_hegrenade", "weapon_flashbang", "weapon_smokegrenade", ct ? "weapon_incgrenade" : "weapon_molotov" })
                    p.GiveNamedItem(g);
                break;
            case "Free Defuse Kit":
                if (ct) p.GiveNamedItem(Catalog.Defuser);
                break;
            case "$300":
                AddMoney(p, 300);
                break;
            case "Molotov Trap":
                MolotovAtFeet(p, pawn);
                break;
            case "Weapon Drop Trap":
                if (pawn.WeaponServices?.ActiveWeapon.Value is { } active && !active.DesignerName.Contains("knife") && active.DesignerName != "weapon_c4")
                    p.DropActiveWeapon();
                break;
            case "Flashbang Trap":
                pawn.FlashMaxAlpha = 255;
                pawn.FlashDuration = 4f;
                Utilities.SetStateChanged(pawn, "CCSPlayerPawnBase", "m_flFlashDuration");
                Utilities.SetStateChanged(pawn, "CCSPlayerPawnBase", "m_flFlashMaxAlpha");
                break;
            case "Two-Bullet Magazine Trap":
                if (pawn.WeaponServices?.ActiveWeapon.Value is { } wpn && wpn.Clip1 > 2)
                {
                    wpn.Clip1 = 2;
                    Utilities.SetStateChanged(wpn, "CBasePlayerWeapon", "m_iClip1");
                }
                break;
            default:
                return;
        }
        if (!p.IsBot) p.PrintToCenter(IsTrap(item) ? $"PIÈGE : {item}" : item);
        // in the chat and the log too: the center text alone went unnoticed (first real game)
        var inHand = pawn.WeaponServices?.ActiveWeapon.Value;
        Log($"effect {item} on {p.PlayerName}: hp {pawn.Health}, in hand {inHand?.DesignerName} ({inHand?.Clip1} in the clip)");
        if (IsTrap(item)) p.PrintToChat($" {ChatColors.Red}[AP] PIÈGE{ChatColors.Default} : {TrapLabel(item)}");
    }

    /// The molotov at the feet: a molotov projectile made by the plugin does not burst (no think
    /// function without the game's own Create, tested on a bot), and an "inferno" entity made by hand
    /// goes out at once. So the trap is the fire's damage: 7 HP every half second for 3 s (about what
    /// standing in a molotov costs before stepping out), deadly like a real one.
    private void MolotovAtFeet(CCSPlayerController p, CCSPlayerPawn pawn)
    {
        // what it looks like: the game's own molotov burst and ground fire, as particles (chambior saw no fire)
        if (pawn.AbsOrigin is { } o)
            foreach (var fx in new[] { "particles/inferno_fx/explosion_molotov_air.vpcf", "particles/inferno_fx/incendiary_groundfire.vpcf" })
            {
                var ps = Utilities.CreateEntityByName<CParticleSystem>("info_particle_system");
                if (ps == null) continue;
                ps.EffectName = fx;
                ps.StartActive = true;
                ps.Teleport(new Vector(o.X, o.Y, o.Z + 2), new QAngle(0, 0, 0), new Vector(0, 0, 0));
                ps.DispatchSpawn();
                ps.AcceptInput("Start");
                AddTimer(3.5f, () => { if (ps.IsValid) ps.AcceptInput("Kill"); });
            }
        for (var i = 1; i <= 6; i++)
            AddTimer(0.5f * i, () =>
            {
                if (p is not { IsValid: true, PawnIsAlive: true } || p.PlayerPawn.Value is not { } pw) return;
                if (pw.Health <= 7) { pw.CommitSuicide(false, true); return; }
                pw.Health -= 7;
                Utilities.SetStateChanged(pw, "CBaseEntity", "m_iHealth");
            });
    }

    private bool _roundOver;

    private void RegisterItemEffects()
    {
        RegisterEventHandler<EventRoundEnd>((_, _) => { _roundOver = true; return HookResult.Continue; });
        RegisterEventHandler<EventRoundFreezeEnd>((_, _) =>
        {
            _roundOver = false;
            if (_pendingTraps.Count == 0) return HookResult.Continue;
            AddTimer(30f, () =>
            {
                var me = Utilities.GetPlayers().FirstOrDefault(p => IsP(p));
                if (_pendingTraps.Count == 0 || me is not { PawnIsAlive: true } || !ScenarioLive || _roundOver) return;   // the round after
                var traps = _pendingTraps.ToList();
                _pendingTraps.Clear();
                foreach (var t in traps) ApplyEffect(me, t);
            });
            return HookResult.Continue;
        });
    }
}
