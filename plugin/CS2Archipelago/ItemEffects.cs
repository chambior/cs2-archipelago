using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Fillers and traps (brief 4.8, apworld data.py FILLERS / TRAPS): what they do when received.
///   Fillers, for the living player in a scenario, lost otherwise (brief): Free Healthshot, Instant
///   Reload (magazines full), Free Grenades (HE, flash, smoke, molotov/incendiary), Free Defuse Kit
///   (CT), $300 (above the cap is lost).
///   Traps, now if the player is alive, else at his next spawn: Molotov Trap (a molotov at his feet),
///   Weapon Drop Trap (the weapon in hand falls), Flashbang Trap (blinded as by a flash in the face),
///   Two-Bullet Magazine Trap (2 bullets left in the weapon in hand).
public partial class ApPlugin
{
    private readonly List<string> _pendingTraps = new();

    internal static bool IsTrap(string item) => item.EndsWith(" Trap");

    /// The effect of an item received (ReceiveItem), on the human player.
    internal void ApplyItemEffect(string item)
    {
        var me = Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false });
        if (IsTrap(item))
        {
            if (me is { PawnIsAlive: true } && ScenarioLive) ApplyEffect(me, item);
            else { _pendingTraps.Add(item); Log($"trap {item} for the next spawn"); }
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
    }

    /// A molotov at the player's feet: the projectile, owned by the player (so the fire is "his"), live,
    /// with its fuse at now; it is dropped from just above his feet and bursts on the ground.
    private void MolotovAtFeet(CCSPlayerController p, CCSPlayerPawn pawn)
    {
        if (pawn.AbsOrigin is not { } o) return;
        var m = Utilities.CreateEntityByName<CMolotovProjectile>("molotov_projectile");
        if (m == null) { Log("molotov trap: could not create the projectile"); return; }
        m.TeamNum = p.TeamNum;
        m.Thrower.Raw = pawn.EntityHandle.Raw;
        m.OriginalThrower.Raw = pawn.EntityHandle.Raw;
        m.OwnerEntity.Raw = pawn.EntityHandle.Raw;
        m.DispatchSpawn();
        m.Teleport(new Vector(o.X, o.Y, o.Z + 32), new QAngle(0, 0, 0), new Vector(0, 0, -400));
        m.IsLive = true;
        m.DetonateTime = Server.CurrentTime + 0.1f;
        m.AcceptInput("InitializeSpawnFromWorld");
    }

    private void RegisterItemEffects()
    {
        RegisterEventHandler<EventPlayerSpawn>((e, _) =>
        {
            if (_pendingTraps.Count == 0 || e.Userid is not { IsValid: true, IsBot: false } p) return HookResult.Continue;
            var traps = _pendingTraps.ToList();
            _pendingTraps.Clear();
            // after the freeze time would be kinder, but the brief only says "at the next spawn": 3 s after it
            AddTimer(3f, () => { foreach (var t in traps) ApplyEffect(p, t); });
            return HookResult.Continue;
        });
    }
}
