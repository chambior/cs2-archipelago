using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// First gameplay pieces of the end-to-end skeleton: items received are recorded (their effect
/// comes with the economy and the scenarios), and the "N Kills in a Round" locations are sent.
public partial class ApPlugin
{
    private readonly Dictionary<int, int> _killsThisRound = new();

    internal void ReceiveItem(int index, string name, string from)
    {
        if (index < State.ItemIndex) return;          // already applied (reconnection replays everything)
        State.Items.Add(name);
        State.ItemIndex = index + 1;
        State.Save();
        var who = from == Ap.SlotName ? "" : $" ({from})";
        Announce($"reçu {ChatColors.Green}{name}{ChatColors.Default}{who}");
        UpdateProhibited();
        ApplyMoneyCap();
    }

    private void RegisterRoundTracking()
    {
        RegisterEventHandler<EventRoundStart>((_, _) => { _killsThisRound.Clear(); return HookResult.Continue; });
        RegisterEventHandler<EventPlayerDeath>((e, _) =>
        {
            if (e.Attacker is not { IsValid: true, IsBot: false } a || e.Userid is not { IsValid: true } v || a.Slot == v.Slot)
                return HookResult.Continue;
            if (a.TeamNum == v.TeamNum) return HookResult.Continue;
            var n = _killsThisRound[a.Slot] = _killsThisRound.GetValueOrDefault(a.Slot) + 1;
            // B. kills in a round (the brief counts them in Classic only: scenarios come later)
            if (n <= 5) Ap.Check(n == 1 ? "1 Kill in a Round" : $"{n} Kills in a Round");
            return HookResult.Continue;
        });
    }
}
