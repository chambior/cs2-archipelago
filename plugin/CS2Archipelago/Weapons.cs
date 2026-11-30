using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace CS2Archipelago;

/// Taking one weapon from a player without crashing the server: never Remove() a weapon that is
/// held (or that was given in the same frame) — the engine then networks a dead entity
/// ("WriteEnterPVS: GetEntServerClass failed", segfault, seen twice on gungnir). Instead the player
/// switches to it and drops it, and the dropped weapon is removed a frame later.
public partial class ApPlugin
{
    internal void TakeWeapon(CCSPlayerController p, string designerName)
    {
        Server.NextFrame(() =>
        {
            if (p is not { IsValid: true, PawnIsAlive: true } || p.PlayerPawn.Value is not { } pawn) return;
            var w = pawn.WeaponServices?.MyWeapons.Select(h => h.Value)
                .FirstOrDefault(x => x is { IsValid: true } && Catalog.Normalize(x.DesignerName) == Catalog.Normalize(designerName));
            if (w == null) return;
            p.ExecuteClientCommandFromServer($"use {w.DesignerName}");
            AddTimer(0.1f, () =>
            {
                if (p is not { IsValid: true, PawnIsAlive: true } || !w.IsValid) return;
                var active = p.PlayerPawn.Value?.WeaponServices?.ActiveWeapon.Value;
                if (active == null || active.Handle != w.Handle) return;      // could not switch to it: leave it
                p.DropActiveWeapon();
                AddTimer(0.1f, () => { if (w.IsValid) w.AcceptInput("Kill"); });
            });
        });
    }
    // Tried and dropped: DropActivePlayerWeapon on a weapon not in hand (fine for an M4, but the player
    // picked it up again at once, and grenades do not drop); RemovePlayerItem then Kill (the player's
    // client crashed: "CopyExistingEntity: missing client entity"). Locked pickups are now refused
    // upstream (BuyBlock.OnCanAcquire), this is only the safety net.
}
