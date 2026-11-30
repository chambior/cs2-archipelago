using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Helpers;
using CounterStrikeSharp.API;

namespace CS2Archipelago;

/// The connection to the Archipelago room. Its callbacks run on the client's threads: anything
/// that touches the game goes through Server.NextFrame.
internal sealed class ApClient(ApPlugin plugin)
{
    public const string Game = "Counter-Strike 2";
    private ArchipelagoSession? _session;
    private readonly object _lock = new();
    public Dictionary<string, object> SlotData { get; private set; } = new();
    public bool Connected => _session?.Socket.Connected == true;
    public string SlotName => _session?.Players.ActivePlayer.Name ?? "";

    public void Connect(string server, string slot, string password)
    {
        lock (_lock)
        {
            Disconnect();
            try
            {
                var uri = server.Contains("://") ? new Uri(server) : new Uri("ws://" + server);
                var session = ArchipelagoSessionFactory.CreateSession(uri);
                session.Items.ItemReceived += OnItemReceived;
                var result = session.TryConnectAndLogin(Game, slot, ItemsHandlingFlags.AllItems,
                    password: string.IsNullOrEmpty(password) ? null : password, requestSlotData: true);
                if (result is LoginFailure fail)
                {
                    plugin.Log($"login failed: {string.Join("; ", fail.Errors)}");
                    plugin.Announce($"connexion à {server} impossible : {string.Join("; ", fail.Errors)}");
                    return;
                }
                _session = session;
                SlotData = ((LoginSuccessful)result).SlotData ?? new();
                plugin.Log($"connected to {server} as {slot}");
                plugin.Announce($"connecté à la room ({server}, slot {slot})");
                // locations done while offline go out now
                var pending = plugin.State.Checked.Select(n => LocationId(n)).Where(id => id > 0).ToArray();
                if (pending.Length > 0) session.Locations.CompleteLocationChecks(pending);
            }
            catch (Exception e)
            {
                plugin.Log($"connection error: {e.Message}");
                plugin.Announce($"erreur de connexion : {e.Message}");
            }
        }
    }

    public void Disconnect()
    {
        try { _session?.Socket.DisconnectAsync().Wait(2000); } catch { /* already gone */ }
        _session = null;
    }

    public string StatusLine() => _session == null ? "not connected" :
        $"connected as {_session.Players.ActivePlayer.Name} (slot {_session.ConnectionInfo.Slot})";

    public long LocationId(string name) => _session?.Locations.GetLocationIdFromName(Game, name) ?? -1;

    /// A location is done: kept in the state (sent again on the next connection if offline).
    public void Check(string locationName)
    {
        if (!plugin.State.Checked.Add(locationName)) return;
        plugin.State.Save();
        var id = LocationId(locationName);
        if (id > 0)
        {
            try { _session!.Locations.CompleteLocationChecks(id); }
            catch (Exception e) { plugin.Log($"send {locationName}: {e.Message}"); }
        }
        plugin.Announce($"location : {locationName}");
    }

    private void OnItemReceived(ReceivedItemsHelper helper)
    {
        while (helper.Any())
        {
            var index = helper.Index;            // index of the next item, before dequeue
            var item = helper.DequeueItem();
            var name = item.ItemName ?? $"#{item.ItemId}";
            var from = item.Player?.Name ?? "?";
            Server.NextFrame(() => plugin.ReceiveItem(index, name, from));
        }
    }
}
