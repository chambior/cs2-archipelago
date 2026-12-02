using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Helpers;
using Archipelago.MultiClient.Net.BounceFeatures.DeathLink;
using Archipelago.MultiClient.Net.MessageLog.Messages;
using Archipelago.MultiClient.Net.Models;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Modules.Utils;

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
            session.MessageLog.OnMessageReceived += OnMessage;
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
            // Death Link (YAML death_link): deaths go both ways
            _deathLink = null;
            if (SlotData.TryGetValue("death_link", out var dlv) && Convert.ToInt64(dlv) == 1)
            {
                _deathLink = session.CreateDeathLinkService();
                _deathLink.OnDeathLinkReceived += link =>
                    Server.NextFrame(() => plugin.OnDeathLink(link.Source, link.Cause));
                _deathLink.EnableDeathLink();
                plugin.Log("death link on");
            }
            // the room replays the items now: the new ones were found while offline, with no message
            CatchingUpUntil = DateTime.UtcNow.AddSeconds(5);
            Server.NextFrame(plugin.GoToStart);
            // locations the room counts as done but we never checked (another player's collect): known
            // here too, for the menu's "!" and the reminders
            var done = session.Locations.AllLocationsChecked.Select(id => session.Locations.GetLocationNameFromId(id, Game))
                .Where(n => !string.IsNullOrEmpty(n)).ToList();
            Server.NextFrame(() =>
            {
                var added = done.Count(n => plugin.State.Checked.Add(n!));
                if (added > 0) { plugin.State.Save(); plugin.Log($"{added} locations done by the room (collect / release) noted"); }
            });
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

    private Archipelago.MultiClient.Net.BounceFeatures.DeathLink.DeathLinkService? _deathLink;
    public bool DeathLinkOn => _deathLink != null && Connected;

    public void SendDeathLink(string cause)
    {
        try { _deathLink?.SendDeathLink(new Archipelago.MultiClient.Net.BounceFeatures.DeathLink.DeathLink(SlotName, cause)); }
        catch (Exception e) { plugin.Log($"death link: {e.Message}"); }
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
        // connected: the room's message says what was found and for whom (OnMessage)
        if (!Connected || id <= 0) plugin.Announce($"location faite : {ChatColors.Green}{locationName}{ChatColors.Default} (envoyée à la reconnexion)");
    }

    /// Until then, items received are a replay after a connection (announced by ReceiveItem).
    public DateTime CatchingUpUntil { get; private set; }

    private static string Color(ItemInfo i) =>
        i.Flags.HasFlag(ItemFlags.Trap) ? $"{ChatColors.Red}" :
        i.Flags.HasFlag(ItemFlags.Advancement) ? $"{ChatColors.Purple}" :
        i.Flags.HasFlag(ItemFlags.NeverExclude) ? $"{ChatColors.LightBlue}" : $"{ChatColors.Default}";

    /// The room's item messages that concern this slot, in plain French in the chat:
    ///   Trouvé AK-47 — Dust II - Classic Victory           (own item)
    ///   Trouvé Progressive Sword pour Alice — 3 Kills…     (someone else's item)
    ///   Alice t'envoie AWP — Fire Temple                   (found by someone else)
    private void OnMessage(LogMessage message)
    {
        if (message is not ItemSendLogMessage m || message is HintItemSendLogMessage) return;
        if (!m.IsSenderTheActivePlayer && !m.IsReceiverTheActivePlayer) return;
        var item = $"{Color(m.Item)}{m.Item.ItemName}{ChatColors.Default}";
        var where = $"{ChatColors.Grey}({m.Item.LocationName}){ChatColors.Default}";
        string Who(PlayerInfo p) => $"{ChatColors.Yellow}{p.Alias ?? p.Name}{ChatColors.Default}";
        // one of our locations that we did not check ourselves: the room gave its item away (the other
        // player's collect when he reaches his goal, a release): kept as done, said as such
        var loc = m.Item.LocationName;
        if (m.IsSenderTheActivePlayer && loc != null && !plugin.State.Checked.Contains(loc))
        {
            Server.NextFrame(() => { if (plugin.State.Checked.Add(loc)) plugin.State.Save(); });
            plugin.Announce($"{Who(m.Receiver)} a récupéré {item} {where} (sans toi : collect / release)");
            return;
        }
        var text = m.IsSenderTheActivePlayer && m.IsReceiverTheActivePlayer ? $"trouvé {item} {where}"
            : m.IsSenderTheActivePlayer ? $"trouvé {item} pour {Who(m.Receiver)} {where}"
            : $"{Who(m.Sender)} t'envoie {item} {where}";
        plugin.Announce(text);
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
            // slot 0 is the room itself (server console, !getitem…): no ItemSend message comes for it
            var fromRoom = item.Player == null || item.Player.Slot == 0;
            Server.NextFrame(() => plugin.ReceiveItem(index, name, from, fromRoom));
        }
    }
}
