using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace CS2Archipelago;

/// Taking one weapon from a player without crashing the server: never Remove() a weapon that is
/// held (or that was given in the same frame) — the engine then networks a dead entity
/// ("WriteEnterPVS: GetEntServerClass failed", segfault, seen twice on gungnir). Instead the weapon
/// leaves the inventory (not in hand) and is killed a frame later.
public partial class ApPlugin
{
    internal void TakeWeapon(CCSPlayerController p, string designerName)
    {
        Server.NextFrame(() =>
        {
            if (Find(p, designerName) is not { } w) return;
            // never the active weapon: the player goes to the knife first
            if (p.PlayerPawn.Value?.WeaponServices?.ActiveWeapon.Value?.Handle == w.Handle)
            {
                p.ExecuteClientCommandFromServer("use weapon_knife");
                AddTimer(0.3f, () => Strip(p, w, designerName));
            }
            else Strip(p, w, designerName);
        });
    }

    /// Out of the inventory (RemovePlayerItem), then the entity is killed a frame later. Dropping did
    /// not do: a dropped M4A4 was picked up again at once, grenades could not be dropped at all.
    private void Strip(CCSPlayerController p, CBasePlayerWeapon w, string designerName)
    {
        if (!w.IsValid || !Owned(p, w) || p.PlayerPawn.Value is not { } pawn) return;
        if (p.PlayerPawn.Value?.WeaponServices?.ActiveWeapon.Value?.Handle == w.Handle)
        { Log($"could not take back {designerName} from {p.PlayerName} (still in hand)"); return; }
        pawn.RemovePlayerItem(w);
        Server.NextFrame(() => { if (w.IsValid) w.AcceptInput("Kill"); });
    }

    private static CBasePlayerWeapon? Find(CCSPlayerController p, string designerName) =>
        p is not { IsValid: true, PawnIsAlive: true } ? null : p.PlayerPawn.Value?.WeaponServices?.MyWeapons.Select(h => h.Value)
            .FirstOrDefault(x => x is { IsValid: true } && Catalog.Normalize(x.DesignerName) == Catalog.Normalize(designerName));

    private static bool Owned(CCSPlayerController p, CBasePlayerWeapon w) =>
        p is { IsValid: true, PawnIsAlive: true } && (p.PlayerPawn.Value?.WeaponServices?.MyWeapons.Any(h => h.Value?.Handle == w.Handle) ?? false);
}
