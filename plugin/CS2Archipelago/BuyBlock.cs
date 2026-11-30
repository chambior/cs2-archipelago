using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.Memory.DynamicFunctions;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Blocking a purchase before the game charges for it: CCSPlayer_ItemServices::CanAcquire, whose
/// signature ships with CounterStrikeSharp's gamedata (repaired by CounterStrikeSharp after a CS2
/// update, not by us). Only humans and only buys: bots buy anything, picking up is allowed (brief).
/// If the hook cannot be set, the after-purchase fallback (Economy.OnNativePurchase) still applies.
/// mp_items_prohibited was tried first: it blocks nothing on this server (CS2 1.42).
public partial class ApPlugin
{
    private bool _canAcquireHooked;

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
            if ((AcquireMethod)hook.GetParam<int>(2) != AcquireMethod.Buy) return HookResult.Continue;
            var itemPtr = hook.GetParam<nint>(1);
            if (itemPtr == 0) return HookResult.Continue;
            var defIndex = new CEconItemView(itemPtr).ItemDefinitionIndex;
            var entity = Catalog.DefIndex.FirstOrDefault(kv => kv.Value == defIndex).Key;
            if (entity == null) return HookResult.Continue;

            var services = new CCSPlayer_ItemServices(hook.GetParam<nint>(0));
            var player = services.Pawn.Value?.Controller.Value?.As<CCSPlayerController>();
            if (player is not { IsValid: true } || player.IsBot) return HookResult.Continue;

            // kevlar + helmet with only the kevlar unlocked: refused, buy the kevlar instead
            if (Unlocked(entity)) return HookResult.Continue;
            player.PrintToChat($" {ChatColors.Red}[AP]{ChatColors.Default} pas encore débloqué : {entity.Replace("weapon_", "").Replace("item_", "")}");
            hook.SetReturn(AcquireResult.NotAllowedByProhibition);
            return HookResult.Handled;
        }
        catch (Exception e)
        {
            Log($"CanAcquire: {e.Message}");
            return HookResult.Continue;
        }
    }
}
