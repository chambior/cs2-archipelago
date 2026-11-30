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
    public Dictionary<string, object> SlotData { get; private set; } = new();
    public bool Connected => _session?.Socket.Connected == true;
    public string SlotName => _session?.Players.ActivePlayer.Name ?? "";

    private readonly SemaphoreSlim _gate = new(1, 1);

    /// Async all the way: the blocking TryConnectAndLogin timed out inside CounterStrikeSharp
    /// (it works in a plain console program).
    public async Task Connect(string server, string slot, string password)
    {
        await _gate.WaitAsync();
        try
        {
            Disconnect();
            var uri = server.Contains("://") ? new Uri(server) : new Uri("ws://" + server);
            var session = ArchipelagoSessionFactory.CreateSession(uri);
            _sessionIndex = 0;
            session.Items.ItemReceived += OnItemReceived;
            session.Socket.ErrorReceived += (e, m) => plugin.Log($"socket error: {m}\n{e}");
            session.Socket.SocketClosed += r => plugin.Log($"socket closed: {r}");
            session.Socket.SocketOpened += () => plugin.Log("socket opened");
            await session.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(15));
            var result = await session.LoginAsync(Game, slot, ItemsHandlingFlags.AllItems, null, null, null,
                string.IsNullOrEmpty(password) ? null : password, true).WaitAsync(TimeSpan.FromSeconds(15));
            if (result is LoginFailure fail)
            {
                plugin.Log($"login failed: {string.Join("; ", fail.Errors)}");
                plugin.Announce($"connexion à {server} refusée : {string.Join("; ", fail.Errors)}");
                return;
            }
            _session = session;
            SlotData = ((LoginSuccessful)result).SlotData ?? new();
            plugin.Log($"connected to {server} as {slot}");
            plugin.Announce($"connecté à la room ({server}, slot {slot})");
            // locations done while offline go out now
            var pending = plugin.State.Checked.Select(LocationId).Where(id => id > 0).ToArray();
            if (pending.Length > 0) await session.Locations.CompleteLocationChecksAsync(pending);
        }
        catch (Exception e)
        {
            var msg = e is AggregateException ae ? ae.Flatten().InnerException?.Message ?? e.Message : e.Message;
            plugin.Log($"connection error ({e.GetType().Name}): {msg}\n{e}");
            plugin.Announce($"erreur de connexion : {msg}");
        }
        finally { _gate.Release(); }
    }

    public void Disconnect()
    {
        try { _session?.Socket.DisconnectAsync().Wait(2000); } catch { /* already gone */ }
        _session = null;
    }

    public string StatusLine() => _session == null ? "not connected" :
        $"connected as {_session.Players.ActivePlayer.Name} (slot {_session.ConnectionInfo.Slot})";

    public void GoalAchieved()
    {
        try { _session?.SetGoalAchieved(); } catch (Exception e) { plugin.Log($"goal: {e.Message}"); }
    }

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

    // the room sends every item again from the start on each connection (AllItems): the n-th item
    // of the session is the n-th item of the slot, applied only if not applied before
    private int _sessionIndex;

    private void OnItemReceived(ReceivedItemsHelper helper)
    {
        while (helper.Any())
        {
            var index = _sessionIndex++;
            var item = helper.DequeueItem();
            var name = item.ItemName ?? $"#{item.ItemId}";
            var from = item.Player?.Name ?? "?";
            Server.NextFrame(() => plugin.ReceiveItem(index, name, from));
        }
    }
}
