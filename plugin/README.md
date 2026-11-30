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

In game: **`!ap`** opens the menu (CS2MenuManager WASD menu: W/S move, E choose, Shift back,
Tab close): *Jouer* (the seed's maps, locked ones greyed, then the scenarios unlocked there),
*Acheter* (by category, discounted prices; buy zone and buy time like the native menu, unless the
scenario allows buying anywhere), *Progression*, *Réglages* (starting pistol, allied bots).
Shortcuts: `!shop`, `!pistol`. Needs CS2MenuManager 1.0.43 on the server (shared + its plugin).

Economy: $800 to start; money and arsenal kept between rounds, scenarios and maps while alive
(death: weapons lost, money kept); cap $10000 + $2000 per Money Cap Increase; +$100 per kill per
Kill Bonus; -20 % per category Discount; free kevlar / helmet / kit with the 3rd / 4th armor and the
2nd kit. A native purchase of something locked is undone and refunded (no game signature: nothing
breaks on a CS2 update); a weapon picked up but locked is taken back at the end of the round.

Status: end-to-end skeleton (connection, items recorded, "N Kills in a Round" sent). Economy,
purchases, scenarios and achievements come next (see the brief's order).
