using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// Death Link (YAML death_link): the player's death is sent to the room, a death received kills him.
/// Only in the scenarios where a death matters: not Survival nor Arms Race (deaths are part of the
/// game there, they would flood the room), nor Prefire (a death only restarts the course).
public partial class ApPlugin
{
    private static readonly HashSet<string> DeathLinkScenarios = ["Classic", "Retake", "Defense", "Boss"];
    private bool _killedByLink;

    internal void OnDeathLink(string source, string? cause)
    {
        var me = Utilities.GetPlayers().FirstOrDefault(p => IsP(p) && p.PawnIsAlive);
        Announce($"{ChatColors.Red}Death Link{ChatColors.Default} : {source}{(string.IsNullOrEmpty(cause) ? "" : $" ({cause})")}");
        if (me == null || !ScenarioLive || !DeathLinkScenarios.Contains(State.CurrentScenario)) return;
        _killedByLink = true;
        me.PlayerPawn.Value?.CommitSuicide(false, true);
    }

    private void RegisterDeathLink()
    {
        RegisterEventHandler<EventPlayerDeath>((e, _) =>
        {
            if (e.Userid is not { IsValid: true } p || !IsP(p)) return HookResult.Continue;
            if (_killedByLink) { _killedByLink = false; return HookResult.Continue; }      // no echo
            if (!Ap.DeathLinkOn || !ScenarioLive || !DeathLinkScenarios.Contains(State.CurrentScenario)) return HookResult.Continue;
            var by = e.Weapon == "planted_c4" ? "soufflé par la bombe"
                : e.Attacker is { IsValid: true } a && a.Slot != p.Slot ? $"tué par {a.PlayerName} ({e.Weapon})"
                : e.Weapon is "inferno" or "molotov" ? "brûlé vif" : "mort tout seul";
            Ap.SendDeathLink($"{p.PlayerName} : {by} sur {MapItemName}");
            return HookResult.Continue;
        });
    }
}
