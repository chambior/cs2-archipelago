using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Menu;
using CounterStrikeSharp.API.Modules.Utils;

namespace CS2Archipelago;

/// The plugin's buy menu (brief 4.7): everything unlocked, both sides' weapons, discounted prices.
/// !shop (or css_shop in the console); !pistol to choose the free starting pistol.
public partial class ApPlugin
{
    [ConsoleCommand("css_shop", "Archipelago buy menu")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void CmdShop(CCSPlayerController? p, CommandInfo _)
    {
        if (p is not { IsValid: true }) return;
        var menu = new ChatMenu($"Achats ({p.InGameMoneyServices?.Account ?? 0} $)");
        foreach (var cat in new[] { Catalog.Pistols, Catalog.Smgs, Catalog.Shotguns, Catalog.MachineGuns, Catalog.Rifles, Catalog.Snipers, Catalog.Grenades, Catalog.Gear })
        {
            var items = Catalog.Weapons.Where(e => e.Category == cat && State.Has(e.Item)).ToList();
            if (items.Count > 0) menu.AddMenuOption($"{cat} ({items.Count})", (pl, _) => OpenCategory(pl, cat));
        }
        if (ArmorLevel >= 1) menu.AddMenuOption($"Kevlar {Catalog.KevlarPrice} $", (pl, _) => Buy(pl, Catalog.Kevlar, Catalog.KevlarPrice));
        if (ArmorLevel >= 2) menu.AddMenuOption($"Kevlar + casque {Catalog.KevlarPrice + Catalog.HelmetPrice} $", (pl, _) => Buy(pl, Catalog.KevlarHelmet, Catalog.KevlarPrice + Catalog.HelmetPrice));
        if (KitLevel >= 1) menu.AddMenuOption($"Kit de désamorçage {Catalog.KitPrice} $", (pl, _) => Buy(pl, Catalog.Defuser, Catalog.KitPrice));
        MenuManager.OpenChatMenu(p, menu);
    }

    private void OpenCategory(CCSPlayerController p, string cat)
    {
        var menu = new ChatMenu(cat);
        foreach (var e in Catalog.Weapons.Where(e => e.Category == cat && State.Has(e.Item)))
        {
            var entity = e.Entity == "weapon_molotov" && p.TeamNum == (byte)CsTeam.CounterTerrorist ? "weapon_incgrenade" : e.Entity;
            menu.AddMenuOption($"{e.Item} {Price(e)} $", (pl, _) => Buy(pl, entity, Price(e)));
        }
        MenuManager.OpenChatMenu(p, menu);
    }

    private void Buy(CCSPlayerController p, string entity, int price)
    {
        if (p is not { IsValid: true, PawnIsAlive: true } || p.InGameMoneyServices is not { } m) return;
        if (m.Account < price) { p.PrintToChat($" {ChatColors.Red}[AP]{ChatColors.Default} pas assez d'argent ({m.Account} $ / {price} $)"); return; }
        SetMoney(p, m.Account - price);
        p.GiveNamedItem(entity);
        p.PrintToChat($" {ChatColors.Green}[AP]{ChatColors.Default} acheté {entity.Replace("weapon_", "").Replace("item_", "")} ({price} $)");
    }

    [ConsoleCommand("css_pistol", "Choose the free starting pistol")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void CmdPistol(CCSPlayerController? p, CommandInfo _)
    {
        if (p is not { IsValid: true }) return;
        var menu = new ChatMenu("Pistolet de départ (gratuit)");
        menu.AddMenuOption("P2000", (pl, _) => SetPistol(pl, Catalog.StartingPistol));
        if (State.Has("Glock-18")) menu.AddMenuOption("Glock-18", (pl, _) => SetPistol(pl, "weapon_glock"));
        if (State.Has("USP-S")) menu.AddMenuOption("USP-S", (pl, _) => SetPistol(pl, "weapon_usp_silencer"));
        MenuManager.OpenChatMenu(p, menu);
    }

    private void SetPistol(CCSPlayerController p, string entity)
    {
        State.StartPistol = entity;
        State.Save();
        p.PrintToChat($" {ChatColors.Green}[AP]{ChatColors.Default} pistolet de départ : {entity.Replace("weapon_", "")} (au prochain round)");
    }
}
