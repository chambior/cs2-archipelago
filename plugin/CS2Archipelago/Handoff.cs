using System.Text.Json.Nodes;
using CounterStrikeSharp.API;

namespace CS2Archipelago;

/// Hosting without typing anything (chambior, like Factorio and Minecraft on gungnir): the host of the
/// room writes who and where to join in Config.HandoffFile; the plugin reads it every 10 s. A seed it
/// has not played yet = a new game: the state starts from zero (css_ap_reset by itself), then it joins.
public partial class ApPlugin
{
    private string _handoffSeen = "";
    private float _handoffTriedAt = -1000;

    private void RegisterHandoff()
    {
        if (string.IsNullOrEmpty(Config.HandoffFile)) return;
        AddTimer(10f, CheckHandoff, CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);
        AddTimer(2f, CheckHandoff);
    }

    private void CheckHandoff()
    {
        string text;
        try { text = File.ReadAllText(Config.HandoffFile); }
        catch (FileNotFoundException) { return; }              // no room with a CS2 slot hosted
        catch (DirectoryNotFoundException) { return; }
        catch (Exception e) { Log($"hand-off: {e.Message}"); return; }
        // the same room: nothing to do if connected, else a new try every 30 s (the AP server was still
        // restarting at the first one)
        if (text == _handoffSeen && (Ap.Connected || Server.CurrentTime - _handoffTriedAt < 30)) return;
        _handoffTriedAt = Server.CurrentTime;
        JsonNode? j;
        try { j = JsonNode.Parse(text); } catch { return; }
        var server = j?["server"]?.ToString() ?? "";
        var slot = j?["slot"]?.ToString() ?? "";
        var password = j?["password"]?.ToString() ?? "";
        var seed = j?["seed"]?.ToString() ?? "";
        if (server == "" || slot == "") return;
        _handoffSeen = text;
        var sameRoom = server == Config.Server && slot == Config.Slot && password == Config.Password && seed == State.Seed;
        if (sameRoom && Ap.Connected) return;
        if (seed != State.Seed)
        {
            Log($"hand-off: new seed {seed}, state from zero");
            ResetState();
            State.Seed = seed;
            State.Save();
        }
        Config.Server = server;
        Config.Slot = slot;
        Config.Password = password;
        SaveConfig();
        Log($"hand-off: joining {server} as {slot}");
        _ = Task.Run(() => Ap.Connect(server, slot, password));
    }
}
