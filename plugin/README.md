# CS2Archipelago (CounterStrikeSharp plugin)

The game side of the Counter-Strike 2 world: connects the server to an Archipelago room,
receives items, sends locations. .NET 10, CounterStrikeSharp 1.0.381, Archipelago.MultiClient.Net 6.7.1.

```bash
dotnet build -c Release plugin/CS2Archipelago   # → bin/Release/net10.0/*.dll (copy all of them)
```

Install: copy every dll of the build into `addons/counterstrikesharp/plugins/CS2Archipelago/`.

Server console:

| | |
|---|---|
| `css_ap_connect <host:port> <slot> [password]` | join a room (saved in the plugin's config, on the server) |
| `css_ap_status` | connection, items, locations |
| `css_ap_disconnect` | leave |

Config: `addons/counterstrikesharp/configs/plugins/CS2Archipelago/CS2Archipelago.json`
(`Server`, `Slot`, `Password`, `AutoConnect`, `DebugApi`). **The debug API (cheats: give items,
complete locations, set money) is off by default**: enable it only on a private server, with a token.

State (items received, locations done, money): `plugins/CS2Archipelago/state.json`.

Status: end-to-end skeleton (connection, items recorded, "N Kills in a Round" sent). Economy,
purchases, scenarios and achievements come next (see the brief's order).
