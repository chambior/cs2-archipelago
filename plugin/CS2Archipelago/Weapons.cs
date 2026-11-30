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
            if (Find(p, designerName) is not { } w || p.PlayerPawn.Value?.ItemServices is not { } isv) return;
            // dropped straight from the inventory, without switching to it (the switch did not go through
            // for grenades: chambior kept a picked-up smoke and flash)
            new CCSPlayer_ItemServices(isv.Handle).DropActivePlayerWeapon(w);
            AddTimer(0.2f, () =>
            {
                if (!w.IsValid) return;
                if (Owned(p, w)) { SwitchAndDrop(p, w, designerName); return; }
                w.AcceptInput("Kill");
            });
        });
    }

    private static CBasePlayerWeapon? Find(CCSPlayerController p, string designerName) =>
        p is not { IsValid: true, PawnIsAlive: true } ? null : p.PlayerPawn.Value?.WeaponServices?.MyWeapons.Select(h => h.Value)
            .FirstOrDefault(x => x is { IsValid: true } && Catalog.Normalize(x.DesignerName) == Catalog.Normalize(designerName));

    private static bool Owned(CCSPlayerController p, CBasePlayerWeapon w) =>
        p is { IsValid: true, PawnIsAlive: true } && (p.PlayerPawn.Value?.WeaponServices?.MyWeapons.Any(h => h.Value?.Handle == w.Handle) ?? false);

    /// Fallback: the player switches to the weapon and drops it.
    private void SwitchAndDrop(CCSPlayerController p, CBasePlayerWeapon w, string designerName)
    {
        p.ExecuteClientCommandFromServer($"use {w.DesignerName}");
        AddTimer(0.3f, () =>
        {
            if (!w.IsValid || !Owned(p, w)) return;
            var active = p.PlayerPawn.Value?.WeaponServices?.ActiveWeapon.Value;
            if (active == null || active.Handle != w.Handle) { Log($"could not take back {designerName} from {p.PlayerName}"); return; }
            p.DropActiveWeapon();
            AddTimer(0.1f, () => { if (w.IsValid) w.AcceptInput("Kill"); });
        });
    }
}
