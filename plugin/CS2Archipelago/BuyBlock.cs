using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.Memory.DynamicFunctions;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Blocking a purchase before the game charges for it: CCSPlayer_ItemServices::CanAcquire, whose
/// signature ships with CounterStrikeSharp's gamedata (repaired by CounterStrikeSharp after a CS2
/// update, not by us). Only humans and only buys: bots buy anything, picking up is allowed (brief:
/// taken back in the next freeze time, Economy.TakeBackLocked).
/// If the hook cannot be set, the after-purchase fallback (Economy.OnNativePurchase) still applies.
/// mp_items_prohibited was tried first: it blocks nothing on this server (CS2 1.42).
public partial class ApPlugin
{
    private bool _canAcquireHooked;
    private readonly Dictionary<(int, string), DateTime> _pickupWarned = new();
    private readonly HashSet<uint> _bombHeldBack = new();      // controller indexes

    private void HookBuys()
    {
        Server.ExecuteCommand("mp_items_prohibited \"\"");
        try
        {
            VirtualFunctions.CCSPlayer_ItemServices_CanAcquireFunc.Hook(OnCanAcquire, HookMode.Pre);
            _canAcquireHooked = true;
        }
        catch (Exception e) { Log($"could not hook CanAcquire (purchases only undone afterwards): {e.Message}"); }
    }

    private void UnhookBuys()
    {
        if (!_canAcquireHooked) return;
        VirtualFunctions.CCSPlayer_ItemServices_CanAcquireFunc.Unhook(OnCanAcquire, HookMode.Pre);
        _canAcquireHooked = false;
    }

    private HookResult OnCanAcquire(DynamicHook hook)
    {
        try
        {
            var method = (AcquireMethod)hook.GetParam<int>(2);
            if (method is not AcquireMethod.Buy) return HookResult.Continue;     // picking up is allowed (brief), taken back at the next round
            var itemPtr = hook.GetParam<nint>(1);
            if (itemPtr == 0) return HookResult.Continue;
            var defIndex = new CEconItemView(itemPtr).ItemDefinitionIndex;
            // the bomb dropped at a player's feet during a take-back is not picked up again until it is over
            if (method == AcquireMethod.PickUp && defIndex == 49 && _bombHeldBack.Count > 0
                && new CCSPlayer_ItemServices(hook.GetParam<nint>(0)).Pawn.Value?.Controller.Value is { } c && _bombHeldBack.Contains(c.Index))
            {
                hook.SetReturn(AcquireResult.NotAllowedByProhibition);
                return HookResult.Handled;
            }
            var entity = Catalog.DefIndex.FirstOrDefault(kv => kv.Value == defIndex).Key;
            if (entity == null) return HookResult.Continue;

            var services = new CCSPlayer_ItemServices(hook.GetParam<nint>(0));
            var player = services.Pawn.Value?.Controller.Value?.As<CCSPlayerController>();
            if (player is not { IsValid: true } || player.IsBot) return HookResult.Continue;

            // kevlar + helmet with only the kevlar unlocked: refused, buy the kevlar instead
            if (Unlocked(entity)) return HookResult.Continue;
            hook.SetReturn(AcquireResult.NotAllowedByProhibition);
            if (method == AcquireMethod.PickUp)
            {
                // asked every tick while standing on the weapon: one message every few seconds
                var key = (player.Slot, entity);
                if (_pickupWarned.TryGetValue(key, out var t) && DateTime.UtcNow - t < TimeSpan.FromSeconds(5)) return HookResult.Handled;
                _pickupWarned[key] = DateTime.UtcNow;
                player.PrintToChat($" {ChatColors.Red}[AP]{ChatColors.Default} pas débloqué, pas ramassable : {entity.Replace("weapon_", "").Replace("item_", "")}");
                return HookResult.Handled;
            }
            player.PrintToChat($" {ChatColors.Red}[AP]{ChatColors.Default} pas encore débloqué : {entity.Replace("weapon_", "").Replace("item_", "")}");
            return HookResult.Handled;
        }
        catch (Exception e)
        {
            Log($"CanAcquire: {e.Message}");
            return HookResult.Continue;
        }
    }
}
