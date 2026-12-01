using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// First gameplay pieces of the end-to-end skeleton: items received are recorded (their effect
/// comes with the economy and the scenarios), and the "N Kills in a Round" locations are sent.
public partial class ApPlugin
{
    private readonly Dictionary<int, int> _killsThisRound = new();

    internal void ReceiveItem(int index, string name, string from, bool fromRoom = false)
    {
        if (index < State.ItemIndex) return;          // already applied (reconnection replays everything)
        State.Items.Add(name);
        State.ItemIndex = index + 1;
        State.Save();
        // live items are announced from the room's message (ApClient.OnMessage), with the finder and
        // the location; only the replay after a connection (items found while offline) is announced here
        if (fromRoom && DateTime.UtcNow >= Ap.CatchingUpUntil)
            Announce($"reçu {ChatColors.Purple}{name}{ChatColors.Default} (de la room)");
        else if (DateTime.UtcNow < Ap.CatchingUpUntil)
            Announce($"reçu pendant ton absence : {ChatColors.Purple}{name}{ChatColors.Default}" +
                     (from == Ap.SlotName ? "" : fromRoom ? " (objet de départ)" : $" (de {ChatColors.Yellow}{from}{ChatColors.Default})"));
        UpdateProhibited();
        ApplyMoneyCap();
        ApplyItemEffect(name);
        ApplyDefaultPistol();
    }

    // per player slot, this round: kills in total and per weapon (location name of the weapon)
    private readonly Dictionary<int, (int Total, Dictionary<string, int> PerWeapon)> _rounds = new();

    /// Event weapon name -> the multi-kill location's weapon name (apworld MULTIKILL_WEAPONS).
    private static string? MultikillWeapon(string w)
    {
        if (w.StartsWith("knife") || w == "bayonet") return "Knife";
        return w switch
        {
            "hkp2000" => "P2000", "taser" => "Zeus x27", "hegrenade" => "HE Grenade",
            "inferno" or "molotov" or "incgrenade" => "Molotov/Incendiary",
            "m4a1_silencer_off" => "M4A1-S", "usp_silencer_off" => "USP-S",
            _ => Catalog.ByEntity.TryGetValue("weapon_" + w, out var e) ? e.Item : null,
        };
    }

    private static readonly HashSet<string> AceWeapons = ["Galil AR", "FAMAS", "AK-47", "M4A4", "M4A1-S", "SG 553", "AUG", "SCAR-20", "G3SG1", "AWP"];

    private int Threshold(string weapon) => weapon switch
    {
        "Knife" or "HE Grenade" or "Molotov/Incendiary" => 1,
        "Zeus x27" => (int)SlotInt("zeus_threshold", 2),
        _ when AceWeapons.Contains(weapon) => (int)SlotInt("ace_threshold", 5),
        _ => (int)SlotInt("multikill_threshold", 4),
    };

    private void RegisterRoundTracking()
    {
        RegisterEventHandler<EventRoundStart>((_, _) => { _rounds.Clear(); return HookResult.Continue; });
        RegisterEventHandler<EventPlayerDeath>((e, _) =>
        {
            if (e.Attacker is not { IsValid: true, IsBot: false } a || e.Userid is not { IsValid: true } v || a.Slot == v.Slot)
                return HookResult.Continue;
            if (a.TeamNum == v.TeamNum) return HookResult.Continue;
            // A and B count in Classic only (brief 4.9)
            if (State.CurrentScenario != "Classic" || !ScenarioLive) return HookResult.Continue;
            var r = _rounds.TryGetValue(a.Slot, out var cur) ? cur : (Total: 0, PerWeapon: new Dictionary<string, int>());
            r.Total++;
            if (r.Total <= 5) Ap.Check(r.Total == 1 ? "1 Kill in a Round" : $"{r.Total} Kills in a Round");
            if (MultikillWeapon(e.Weapon) is { } w)
            {
                var n = r.PerWeapon[w] = r.PerWeapon.GetValueOrDefault(w) + 1;
                if (n >= Threshold(w)) Ap.Check($"{w} Multi-kill");
            }
            _rounds[a.Slot] = r;
            return HookResult.Continue;
        });
    }
}
