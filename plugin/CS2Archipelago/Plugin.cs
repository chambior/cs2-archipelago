using System.Text.Json.Serialization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

public class ApConfig : BasePluginConfig
{
    /// Room to join, set with css_ap_connect (kept in this server-side file, never in git).
    [JsonPropertyName("Server")] public string Server { get; set; } = "";
    [JsonPropertyName("Slot")] public string Slot { get; set; } = "";
    [JsonPropertyName("Password")] public string Password { get; set; } = "";
    /// Connect on load when Server and Slot are set.
    [JsonPropertyName("AutoConnect")] public bool AutoConnect { get; set; } = true;
    /// A file written by the host of the room (gungnir: games/archipelago/bin/apctl, at hosting):
    /// {"server", "slot", "password", "seed"}. Followed every 10 s: a new seed starts the state from
    /// zero and the plugin joins that room. Empty: off (css_ap_connect only).
    [JsonPropertyName("HandoffFile")] public string HandoffFile { get; set; } = "";
    /// Cheat interface for development (give items, complete locations…). Off by default:
    /// the repository is public and the server may be.
    [JsonPropertyName("DebugApi")] public DebugApiConfig DebugApi { get; set; } = new();
}

public class DebugApiConfig
{
    [JsonPropertyName("Enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("Bind")] public string Bind { get; set; } = "127.0.0.1";
    [JsonPropertyName("Port")] public int Port { get; set; } = 27081;
    [JsonPropertyName("Token")] public string Token { get; set; } = "";
}

[MinimumApiVersion(300)]
public partial class ApPlugin : BasePlugin, IPluginConfig<ApConfig>
{
    public override string ModuleName => "CS2Archipelago";
    public override string ModuleVersion => "0.1.0";
    public override string ModuleAuthor => "chambior";
    public override string ModuleDescription => "Counter-Strike 2 as an Archipelago game";

    public ApConfig Config { get; set; } = new();
    internal ApClient Ap = null!;
    internal GameState State = null!;
    private DebugApi? _debug;

    public void OnConfigParsed(ApConfig config) => Config = config;

    public override void Load(bool hotReload)
    {
        State = GameState.Load(Path.Combine(ModuleDirectory, "state.json"));
        Ap = new ApClient(this);
        RegisterRoundTracking();
        RegisterEconomy();
        RegisterScenarios();
        RegisterMapAchievements();
        RegisterPrefire();
        RegisterDefense();
        RegisterSurvival();
        RegisterBoss();
        RegisterArmsRace();
        RegisterRetake();
        RegisterAchievements();
        RegisterItemEffects();
        RegisterDeathLink();
        RegisterZoneMarkers(hotReload);
        RegisterHandoff();
        HookBuys();
        // a hot reload (deploy) keeps the scenario being played: before, the next spawn restarted the
        // match ("ça reset au bout de 2/3 rounds": each deploy)
        if (hotReload && State.CurrentScenario != "" && Server.MapName == State.CurrentMap)
        {
            ScenarioLive = true;
            _restorePending = false;
            if (State.CurrentScenario == "Prefire") StartPrefire(resume: true);
            if (State.CurrentScenario == "Defense") StartDefense(resume: true);
            if (State.CurrentScenario == "Survival") StartSurvival(resume: true);
            if (State.CurrentScenario == "Boss") StartBoss(resume: true);
            if (State.CurrentScenario == "Arms Race") StartArmsRace(resume: true);
            if (State.CurrentScenario == "Retake") StartRetake(resume: true);
        }
        if (Config.DebugApi.Enabled)
        {
            if (string.IsNullOrEmpty(Config.DebugApi.Token)) Log("DebugApi enabled without Token: not started");
            else { _debug = new DebugApi(this, Config.DebugApi); _debug.Start(); }
        }
        if (Config.AutoConnect && Config.Server != "" && Config.Slot != "")
            _ = Task.Run(() => Ap.Connect(Config.Server, Config.Slot, Config.Password));
    }

    /// Before a real game (and for tests): progress, money and arsenal back to the start.
    internal void ResetState()
    {
        State = State.Fresh();
        _pendingTraps.Clear();
        _restorePending = true;
        Log("state reset");
    }

    /// Connected with no scenario chosen yet (a new seed): the seed's start map and scenario
    /// (slot data start_map / start_scenario, both given as precollected items).
    internal void GoToStart()
    {
        if (State.CurrentScenario != "") return;
        var code = Ap.SlotData.TryGetValue("start_map", out var m) ? m?.ToString() : null;
        var sc = Ap.SlotData.TryGetValue("start_scenario", out var s) ? s?.ToString() : null;
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(sc)) return;
        State.CurrentMap = code;
        State.CurrentScenario = sc;
        State.Save();
        Announce($"départ de la seed : {Catalog.Maps.FirstOrDefault(x => x.Code == code).Name ?? code}, {sc}");
        if (Server.MapName != code) Server.ExecuteCommand($"changelevel {code}");
        else StartScenario();
    }

    public override void Unload(bool hotReload)
    {
        _debug?.Stop();
        UnhookBuys();
        Ap.Disconnect();
        State.Save();
    }

    internal void Log(string msg) => Console.WriteLine($"[CS2AP] {msg}");

    /// Message to every human, from any thread.
    internal void Announce(string msg) => Server.NextFrame(() =>
    {
        // also in the server log, without the chat colors (what the player was told)
        Log("chat: " + System.Text.RegularExpressions.Regex.Replace(msg, @"[\x01-\x10]", ""));
        foreach (var p in Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false }))
            p.PrintToChat($" {ChatColors.Purple}[AP]{ChatColors.Default} {msg}");
    });

    // ---------------- console commands (server console / RCON)

    [ConsoleCommand("css_ap_connect", "css_ap_connect <host:port> <slot> [password]: join an Archipelago room")]
    [CommandHelper(minArgs: 1, usage: "<host:port> <slot> [password]", whoCanExecute: CommandUsage.SERVER_ONLY)]
    public void CmdConnect(CCSPlayerController? caller, CommandInfo info)
    {
        // the Source console splits "host:port" at the colon: read the raw line instead
        var words = info.ArgString.Replace(" : ", ":").Replace(" :", ":").Replace(": ", ":")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('"')).ToArray();
        if (words.Length < 2) { info.ReplyToCommand("usage: css_ap_connect <host:port> <slot> [password]"); return; }
        Config.Server = words[0];
        Config.Slot = words[1];
        Config.Password = words.Length > 2 ? words[2] : "";
        info.ReplyToCommand($"connecting to {Config.Server} as {Config.Slot}…");
        SaveConfig();
        _ = Task.Run(() => Ap.Connect(Config.Server, Config.Slot, Config.Password));
    }

    [ConsoleCommand("css_ap_status", "Archipelago connection and progress")]
    [CommandHelper(whoCanExecute: CommandUsage.SERVER_ONLY)]
    public void CmdStatus(CCSPlayerController? _, CommandInfo info) =>
        info.ReplyToCommand(Ap.StatusLine() + $" | {State.Items.Count} items, {State.Checked.Count} locations");

    [ConsoleCommand("css_ap_disconnect", "Leave the Archipelago room")]
    [CommandHelper(whoCanExecute: CommandUsage.SERVER_ONLY)]
    public void CmdDisconnect(CCSPlayerController? _, CommandInfo info)
    {
        Ap.Disconnect();
        // forgotten too: no automatic reconnection to that room at the next start
        Config.Server = Config.Slot = Config.Password = "";
        SaveConfig();
        info.ReplyToCommand("disconnected, room forgotten");
    }

    [ConsoleCommand("css_ap_reset", "Progress, money and arsenal back to the start (a new seed)")]
    [CommandHelper(whoCanExecute: CommandUsage.SERVER_ONLY)]
    public void CmdReset(CCSPlayerController? _, CommandInfo info)
    {
        ResetState();
        info.ReplyToCommand("state reset");
    }

    /// Writes the current config back (the connection settings), in CounterStrikeSharp's config file.
    private void SaveConfig()
    {
        var path = Path.Combine(Server.GameDirectory, "csgo/addons/counterstrikesharp/configs/plugins", ModuleName, ModuleName + ".json");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(Config, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) { Log($"could not save the config: {e.Message}"); }
    }
}
