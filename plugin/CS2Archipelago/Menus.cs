using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Utils;
using CS2MenuManager.API.Class;
using CS2MenuManager.API.Enum;
using CS2MenuManager.API.Menu;

namespace CS2Archipelago;

/// The plugin's in-game menu (CS2MenuManager, WASD: W/S to move, E to choose, Shift back, Tab close).
///   !ap     main menu: Jouer (maps -> scenarios), Acheter, Progression, Réglages
///   !shop   straight to the buy menu;  !pistol  starting pistol
public partial class ApPlugin
{
    [ConsoleCommand("css_ap", "Archipelago menu")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void CmdMenu(CCSPlayerController? p, CommandInfo _) { if (p is { IsValid: true }) MainMenu().Display(p, 0); }

    [ConsoleCommand("css_shop", "Archipelago buy menu")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void CmdShop(CCSPlayerController? p, CommandInfo _) { if (p is { IsValid: true }) BuyMenu(p, null).Display(p, 0); }

    [ConsoleCommand("css_apdifficulty", "Bot difficulty in every scenario: 0 easy, 1 normal, 2 hard, 3 expert")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_AND_SERVER)]
    public void CmdDifficulty(CCSPlayerController? p, CommandInfo info)
    {
        if (info.ArgCount > 1 && int.TryParse(info.GetArg(1), out var d) && d is >= 0 and <= 3) SetDifficulty(d);
        else if (p is { IsValid: true }) DifficultyMenu(null).Display(p, 0);
        else info.ReplyToCommand($"bot difficulty {State.BotDifficulty} (0 to 3)");
    }

    internal static readonly string[] DifficultyNames = ["faciles", "normaux", "difficiles", "experts"];
    internal string DifficultyName => DifficultyNames[Math.Clamp(State.BotDifficulty, 0, 3)];

    /// Bot difficulty for every scenario (chambior): saved, applied at once and at each scenario start.
    private void SetDifficulty(int d)
    {
        State.BotDifficulty = d;
        State.Save();
        Server.ExecuteCommand($"bot_difficulty {d}");
        Announce($"bots {DifficultyNames[d]} (difficulté {d}/3), dès maintenant et dans tous les scénarios");
    }

    private WasdMenu DifficultyMenu(WasdMenu? parent)
    {
        var m = Menu("Difficulté des bots", parent);
        for (var i = 0; i <= 3; i++)
        {
            var d = i;
            m.AddItem($"{DifficultyNames[d]}{(State.BotDifficulty == d ? " (choisi)" : "")}", (p, _) => SetDifficulty(d));
        }
        return m;
    }

    [ConsoleCommand("css_pistol", "Choose the free starting pistol")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void CmdPistol(CCSPlayerController? p, CommandInfo _) { if (p is { IsValid: true }) PistolMenu(null).Display(p, 0); }

    private WasdMenu Menu(string title, WasdMenu? parent)
    {
        var m = new WasdMenu(title, this);
        if (parent != null) m.PrevMenu = parent;
        return m;
    }

    private WasdMenu MainMenu()
    {
        var m = Menu("Archipelago", null);
        m.AddItem("Jouer", (p, _) => MapsMenu(m).Display(p, 0));
        m.AddItem("Acheter", (p, _) => BuyMenu(p, m).Display(p, 0));
        m.AddItem("Progression", (p, _) => ProgressMenu(m).Display(p, 0));
        m.AddItem("Réglages", (p, _) => SettingsMenu(m).Display(p, 0));
        return m;
    }

    // ---------------- Jouer: maps of the seed, then their scenarios

    /// The seed's maps (slot data), or all of them before the first connection.
    private IEnumerable<(string Name, string Code)> SeedMaps()
    {
        var names = Ap.SlotData.TryGetValue("map_names", out var v) && v is Newtonsoft.Json.Linq.JArray a
            ? a.Select(x => x.ToString()).ToHashSet() : null;
        return Catalog.Maps.Where(m => names == null || names.Contains(m.Name));
    }

    private bool ScenarioSanity => Ap.SlotData.TryGetValue("scenariosanity", out var v) && Convert.ToInt64(v) == 1;

    internal bool ScenarioUnlocked(string map, string scenario) => scenario switch
    {
        "Arms Race" => true,                                      // free on every unlocked map (brief 4.6)
        "Classic" => State.Has($"{map} Classic"),
        _ => State.Has(scenario) || ScenarioSanity && State.Has($"{map} {scenario}"),
    };

    private WasdMenu MapsMenu(WasdMenu parent)
    {
        var m = Menu("Jouer : map", parent);
        foreach (var (name, code) in SeedMaps())
        {
            if (State.Has(name)) m.AddItem(name + (Server.MapName == code ? " (ici)" : ""), (p, _) => ScenariosMenu(m, name, code).Display(p, 0));
            else m.AddItem($"{name} (verrouillée)", DisableOption.DisableHideNumber);
        }
        return m;
    }

    private WasdMenu ScenariosMenu(WasdMenu parent, string map, string code)
    {
        var m = Menu($"Jouer : {map}", parent);
        foreach (var (item, label) in Catalog.Scenarios)
        {
            if (ScenarioUnlocked(map, item)) m.AddItem(label, (p, _) => Launch(p, map, code, item, label));
            else m.AddItem($"{label} (verrouillé)", DisableOption.DisableHideNumber);
        }
        return m;
    }

    private void Launch(CCSPlayerController p, string map, string code, string scenario, string label)
    {
        State.CurrentMap = code;
        State.CurrentScenario = scenario;
        State.Save();
        Announce($"{map} : {label}");
        if (Server.MapName != code) Server.ExecuteCommand($"changelevel {code}");
        else StartScenario();
    }

    // ---------------- Acheter (buy zone and buy time, like the native menu)

    /// Same rules as the native buy menu: in the buy zone and during the buy time, unless the
    /// scenario allows buying anywhere (mp_buy_anywhere, e.g. Prefire).
    private string? CannotBuy(CCSPlayerController p)
    {
        if (p is not { PawnIsAlive: true } || p.PlayerPawn.Value is not { } pawn) return "tu es mort";
        var anywhere = ConVar.Find("mp_buy_anywhere")?.GetPrimitiveValue<int>() is int a && a != 0;
        if (!anywhere && !pawn.InBuyZone) return "pas dans une zone d'achat";
        var rules = Utilities.GetGameRules();
        if (rules != null && !rules.WarmupPeriod && rules.BuyTimeEnded) return "temps d'achat écoulé";
        return null;
    }

    private WasdMenu BuyMenu(CCSPlayerController viewer, WasdMenu? parent)
    {
        var m = Menu($"Acheter ({viewer.InGameMoneyServices?.Account ?? 0} $)", parent);
        foreach (var cat in new[] { Catalog.Pistols, Catalog.Smgs, Catalog.Shotguns, Catalog.MachineGuns, Catalog.Rifles, Catalog.Snipers, Catalog.Grenades, Catalog.Gear })
        {
            var n = Catalog.Weapons.Count(e => e.Category == cat && State.Has(e.Item));
            if (n > 0) m.AddItem($"{cat} ({n})", (p, _) => CategoryMenu(p, m, cat).Display(p, 0));
        }
        if (ArmorLevel >= 1) m.AddItem($"Kevlar — {Catalog.KevlarPrice} $", (p, _) => Buy(p, Catalog.Kevlar, Catalog.KevlarPrice));
        if (ArmorLevel >= 2) m.AddItem($"Kevlar + casque — {Catalog.KevlarPrice + Catalog.HelmetPrice} $", (p, _) => Buy(p, Catalog.KevlarHelmet, Catalog.KevlarPrice + Catalog.HelmetPrice));
        if (KitLevel >= 1) m.AddItem($"Kit de désamorçage — {Catalog.KitPrice} $", (p, _) => Buy(p, Catalog.Defuser, Catalog.KitPrice));
        if (m.ItemOptions.Count == 0) m.AddItem("rien de débloqué pour l'instant", DisableOption.DisableHideNumber);
        return m;
    }

    private WasdMenu CategoryMenu(CCSPlayerController viewer, WasdMenu parent, string cat)
    {
        var m = Menu(cat, parent);
        foreach (var e in Catalog.Weapons.Where(e => e.Category == cat && State.Has(e.Item)))
        {
            var entity = e.Entity == "weapon_molotov" && viewer.TeamNum == (byte)CsTeam.CounterTerrorist ? "weapon_incgrenade" : e.Entity;
            var price = Price(e);
            var label = price < e.Price ? $"{e.Item} — {price} $ (-20 %)" : $"{e.Item} — {price} $";
            if (MultikillToDo(e.Item)) label += " !";      // its multi-kill not done yet (chambior)
            m.AddItem(label, (p, _) => Buy(p, entity, price));
        }
        return m;
    }

    /// The weapon's "<item> Multi-kill" location is in the seed and not done yet.
    private bool MultikillToDo(string item)
    {
        var loc = $"{item} Multi-kill";
        return !State.Checked.Contains(loc) && (!Ap.Connected || Ap.LocationId(loc) > 0);
    }

    private void Buy(CCSPlayerController p, string entity, int price)
    {
        if (CannotBuy(p) is { } why) { p.PrintToChat($" {ChatColors.Red}[AP]{ChatColors.Default} {why}"); return; }
        if (p.InGameMoneyServices is not { } money) return;
        if (money.Account < price) { p.PrintToChat($" {ChatColors.Red}[AP]{ChatColors.Default} pas assez d'argent ({money.Account} $ / {price} $)"); return; }
        SetMoney(p, money.Account - price);
        NoteBought();
        p.GiveNamedItem(entity);
        p.PrintToChat($" {ChatColors.Green}[AP]{ChatColors.Default} acheté {entity.Replace("weapon_", "").Replace("item_", "")} ({price} $)");
    }

    // ---------------- Progression, Réglages

    private WasdMenu ProgressMenu(WasdMenu parent)
    {
        var m = Menu("Progression", parent);
        m.AddItem($"Connexion : {Ap.StatusLine()}", DisableOption.DisableHideNumber);
        m.AddItem($"Items reçus : {State.Items.Count}", DisableOption.DisableHideNumber);
        m.AddItem($"Locations faites : {State.Checked.Count}", DisableOption.DisableHideNumber);
        var goal = SeedMaps().Where(x => State.Checked.Contains($"{x.Name} - Classic Victory")).Count();
        m.AddItem($"Objectif : Classique gagné sur {goal} / {SeedMaps().Count()} maps", DisableOption.DisableHideNumber);
        m.AddItem("Derniers items reçus", (p, _) =>
        {
            var last = Menu("Derniers items", m);
            foreach (var i in Enumerable.Reverse(State.Items).Take(12)) last.AddItem(i, DisableOption.DisableHideNumber);
            last.Display(p, 0);
        });
        return m;
    }

    private WasdMenu SettingsMenu(WasdMenu parent)
    {
        var m = Menu("Réglages", parent);
        m.AddItem("Pistolet de départ", (p, _) => PistolMenu(m).Display(p, 0));
        m.AddItem($"Difficulté des bots : {DifficultyName}", (p, _) => DifficultyMenu(m).Display(p, 0));
        m.AddItem(State.AlliesEnabled ? "Bots alliés : activés" : "Bots alliés : désactivés", (p, _) =>
        {
            State.AlliesEnabled = !State.AlliesEnabled;
            State.Save();
            p.PrintToChat($" {ChatColors.Green}[AP]{ChatColors.Default} bots alliés {(State.AlliesEnabled ? "activés" : "désactivés")} (au prochain round)");
            SettingsMenu(parent).Display(p, 0);
        });
        return m;
    }

    private WasdMenu PistolMenu(WasdMenu? parent)
    {
        var m = Menu("Pistolet de départ (gratuit)", parent);
        void Opt(string label, string entity) =>
            m.AddItem(State.StartPistol == entity ? $"{label} (choisi)" : label, (p, _) =>
            {
                State.StartPistol = entity;
                State.Save();
                ApplyDefaultPistol();
                p.PrintToChat($" {ChatColors.Green}[AP]{ChatColors.Default} pistolet de départ : {label} (au prochain round)");
            });
        Opt("P2000", Catalog.StartingPistol);
        if (State.Has("Glock-18")) Opt("Glock-18", "weapon_glock");
        if (State.Has("USP-S")) Opt("USP-S", "weapon_usp_silencer");
        return m;
    }
}
