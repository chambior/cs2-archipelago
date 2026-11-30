namespace CS2Archipelago;

/// What can be bought, per Archipelago item: the CS2 entity, the price (CS2 prices, 2025) and the
/// discount category. Names match the apworld (apworld/cs2/data.py).
internal static class Catalog
{
    internal sealed record Entry(string Item, string Entity, int Price, string Category, string Slot);

    public const string Pistols = "Pistols", Smgs = "SMGs", Shotguns = "Shotguns", MachineGuns = "Machine Guns",
        Rifles = "Rifles", Snipers = "Sniper Rifles", Grenades = "Grenades", Gear = "Gear";

    public static readonly Entry[] Weapons =
    [
        new("Glock-18", "weapon_glock", 200, Pistols, "secondary"),
        new("USP-S", "weapon_usp_silencer", 200, Pistols, "secondary"),
        new("Dual Berettas", "weapon_elite", 300, Pistols, "secondary"),
        new("P250", "weapon_p250", 300, Pistols, "secondary"),
        new("Tec-9", "weapon_tec9", 500, Pistols, "secondary"),
        new("Five-SeveN", "weapon_fiveseven", 500, Pistols, "secondary"),
        new("CZ75-Auto", "weapon_cz75a", 500, Pistols, "secondary"),
        new("Desert Eagle", "weapon_deagle", 700, Pistols, "secondary"),
        new("R8 Revolver", "weapon_revolver", 600, Pistols, "secondary"),
        new("MAC-10", "weapon_mac10", 1050, Smgs, "primary"),
        new("MP9", "weapon_mp9", 1250, Smgs, "primary"),
        new("MP7", "weapon_mp7", 1500, Smgs, "primary"),
        new("MP5-SD", "weapon_mp5sd", 1500, Smgs, "primary"),
        new("UMP-45", "weapon_ump45", 1200, Smgs, "primary"),
        new("P90", "weapon_p90", 2350, Smgs, "primary"),
        new("PP-Bizon", "weapon_bizon", 1400, Smgs, "primary"),
        new("Nova", "weapon_nova", 1050, Shotguns, "primary"),
        new("XM1014", "weapon_xm1014", 2000, Shotguns, "primary"),
        new("Sawed-Off", "weapon_sawedoff", 1100, Shotguns, "primary"),
        new("MAG-7", "weapon_mag7", 1300, Shotguns, "primary"),
        new("M249", "weapon_m249", 5200, MachineGuns, "primary"),
        new("Negev", "weapon_negev", 1700, MachineGuns, "primary"),
        new("Galil AR", "weapon_galilar", 1800, Rifles, "primary"),
        new("FAMAS", "weapon_famas", 2050, Rifles, "primary"),
        new("AK-47", "weapon_ak47", 2700, Rifles, "primary"),
        new("M4A4", "weapon_m4a1", 3100, Rifles, "primary"),
        new("M4A1-S", "weapon_m4a1_silencer", 2900, Rifles, "primary"),
        new("SG 553", "weapon_sg556", 3000, Rifles, "primary"),
        new("AUG", "weapon_aug", 3300, Rifles, "primary"),
        new("SSG 08", "weapon_ssg08", 1700, Snipers, "primary"),
        new("AWP", "weapon_awp", 4750, Snipers, "primary"),
        new("SCAR-20", "weapon_scar20", 5000, Snipers, "primary"),
        new("G3SG1", "weapon_g3sg1", 5000, Snipers, "primary"),
        new("HE Grenade", "weapon_hegrenade", 300, Grenades, "grenade"),
        new("Flashbang", "weapon_flashbang", 200, Grenades, "grenade"),
        new("Smoke Grenade", "weapon_smokegrenade", 300, Grenades, "grenade"),
        new("Molotov/Incendiary", "weapon_molotov", 400, Grenades, "grenade"),     // T; CT gets the incendiary
        new("Decoy Grenade", "weapon_decoy", 50, Grenades, "grenade"),
        new("Zeus x27", "weapon_taser", 200, Gear, "taser"),
        new("Healthshot", "weapon_healthshot", 1000, Gear, "healthshot"),
    ];

    public static readonly Dictionary<string, Entry> ByItem = Weapons.ToDictionary(e => e.Item);
    public static readonly Dictionary<string, Entry> ByEntity = Weapons.ToDictionary(e => e.Entity);

    /// Maps: display name (item) -> CS2 map, in the apworld's order.
    public static readonly (string Name, string Code)[] Maps =
    [
        ("Ancient", "de_ancient"), ("Anubis", "de_anubis"), ("Cache", "de_cache"), ("Cobblestone", "de_cbble"),
        ("Dust II", "de_dust2"), ("Inferno", "de_inferno"), ("Mirage", "de_mirage"), ("Nuke", "de_nuke"),
        ("Overpass", "de_overpass"), ("Train", "de_train"), ("Vertigo", "de_vertigo"),
    ];

    /// Scenarios played in a best-of (item names), plus Classic (one item per map) and Arms Race (free).
    public static readonly (string Item, string Label)[] Scenarios =
    [
        ("Classic", "Classique"), ("Prefire", "Prefire"), ("Retake", "Retake"), ("Defense", "Défense"),
        ("Survival", "Survie"), ("Boss", "Boss"), ("Arms Race", "Course à l'armement"),
    ];

    /// CS2 item definition indexes, for mp_items_prohibited (the native buy menu refuses them).
    public static readonly Dictionary<string, int> DefIndex = new()
    {
        ["weapon_deagle"] = 1, ["weapon_elite"] = 2, ["weapon_fiveseven"] = 3, ["weapon_glock"] = 4, ["weapon_ak47"] = 7,
        ["weapon_aug"] = 8, ["weapon_awp"] = 9, ["weapon_famas"] = 10, ["weapon_g3sg1"] = 11, ["weapon_galilar"] = 13,
        ["weapon_m249"] = 14, ["weapon_m4a1"] = 16, ["weapon_mac10"] = 17, ["weapon_p90"] = 19, ["weapon_mp5sd"] = 23,
        ["weapon_ump45"] = 24, ["weapon_xm1014"] = 25, ["weapon_bizon"] = 26, ["weapon_mag7"] = 27, ["weapon_negev"] = 28,
        ["weapon_sawedoff"] = 29, ["weapon_tec9"] = 30, ["weapon_taser"] = 31, ["weapon_mp7"] = 33, ["weapon_mp9"] = 34,
        ["weapon_nova"] = 35, ["weapon_p250"] = 36, ["weapon_scar20"] = 38, ["weapon_sg556"] = 39, ["weapon_ssg08"] = 40,
        ["weapon_flashbang"] = 43, ["weapon_hegrenade"] = 44, ["weapon_smokegrenade"] = 45, ["weapon_molotov"] = 46,
        ["weapon_decoy"] = 47, ["weapon_incgrenade"] = 48, ["item_kevlar"] = 50, ["item_assaultsuit"] = 51,
        ["item_defuser"] = 55, ["weapon_healthshot"] = 57, ["weapon_m4a1_silencer"] = 60, ["weapon_usp_silencer"] = 61,
        ["weapon_cz75a"] = 63, ["weapon_revolver"] = 64,
    };

    public static readonly Dictionary<int, string> ByDefIndex =
        DefIndex.Where(kv => kv.Key != "weapon_incgrenade").ToDictionary(kv => kv.Value, kv => kv.Key)
            .Concat(new Dictionary<int, string> { [32] = "weapon_hkp2000", [48] = "weapon_molotov" }).ToDictionary();

    public const string StartingPistol = "weapon_hkp2000";       // P2000 for both sides, always owned
    public const string Kevlar = "item_kevlar", KevlarHelmet = "item_assaultsuit", Defuser = "item_defuser";
    public const int KevlarPrice = 650, HelmetPrice = 350, KitPrice = 400;

    /// CS2 entity names that are the same buy under another name (purchase events, team variants).
    public static string Normalize(string entity)
    {
        var e = entity.StartsWith("weapon_") || entity.StartsWith("item_") ? entity : "weapon_" + entity;
        return e switch
        {
            "weapon_incgrenade" => "weapon_molotov",
            "weapon_usp_silencer_off" => "weapon_usp_silencer",
            "weapon_m4a1_silencer_off" => "weapon_m4a1_silencer",
            _ => e,
        };
    }
}
