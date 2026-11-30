"""Static tables of the Counter-Strike 2 world: maps, scenarios, weapons, achievements.

IDs are stable: every list here is append-only. Never reorder or remove an entry,
or rooms generated with an older version stop matching the plugin.
"""
from __future__ import annotations

from dataclasses import dataclass

GAME = "Counter-Strike 2"

# ---------------------------------------------------------------- maps

@dataclass(frozen=True)
class Map:
    name: str   # item / location prefix
    code: str   # CS2 map file


MAPS: list[Map] = [
    Map("Ancient", "de_ancient"),
    Map("Anubis", "de_anubis"),
    Map("Cache", "de_cache"),
    Map("Cobblestone", "de_cbble"),
    Map("Dust II", "de_dust2"),
    Map("Inferno", "de_inferno"),
    Map("Mirage", "de_mirage"),
    Map("Nuke", "de_nuke"),
    Map("Overpass", "de_overpass"),
    Map("Train", "de_train"),
    Map("Vertigo", "de_vertigo"),
]
MAP_NAMES = [m.name for m in MAPS]
MAP_BY_NAME = {m.name: m for m in MAPS}

# ---------------------------------------------------------------- scenarios

# won N times (option wins_required, 1 by default); one victory location per scenario and map
BO_SCENARIOS = ["Prefire", "Retake", "Defense", "Survival", "Boss"]
CLASSIC = "Classic"
ARMS_RACE = "Arms Race"

# ---------------------------------------------------------------- weapons

@dataclass(frozen=True)
class Weapon:
    name: str
    code: str        # CS2 entity name
    category: str


PISTOLS = "Pistols"
SMGS = "SMGs"
SHOTGUNS = "Shotguns"
MACHINE_GUNS = "Machine Guns"
RIFLES = "Rifles"
SNIPERS = "Sniper Rifles"
CATEGORIES = [PISTOLS, SMGS, SHOTGUNS, MACHINE_GUNS, RIFLES, SNIPERS]

WEAPONS: list[Weapon] = [
    Weapon("Glock-18", "weapon_glock", PISTOLS),
    Weapon("USP-S", "weapon_usp_silencer", PISTOLS),
    Weapon("Dual Berettas", "weapon_elite", PISTOLS),
    Weapon("P250", "weapon_p250", PISTOLS),
    Weapon("Tec-9", "weapon_tec9", PISTOLS),
    Weapon("Five-SeveN", "weapon_fiveseven", PISTOLS),
    Weapon("CZ75-Auto", "weapon_cz75a", PISTOLS),
    Weapon("Desert Eagle", "weapon_deagle", PISTOLS),
    Weapon("R8 Revolver", "weapon_revolver", PISTOLS),
    Weapon("MAC-10", "weapon_mac10", SMGS),
    Weapon("MP9", "weapon_mp9", SMGS),
    Weapon("MP7", "weapon_mp7", SMGS),
    Weapon("MP5-SD", "weapon_mp5sd", SMGS),
    Weapon("UMP-45", "weapon_ump45", SMGS),
    Weapon("P90", "weapon_p90", SMGS),
    Weapon("PP-Bizon", "weapon_bizon", SMGS),
    Weapon("Nova", "weapon_nova", SHOTGUNS),
    Weapon("XM1014", "weapon_xm1014", SHOTGUNS),
    Weapon("Sawed-Off", "weapon_sawedoff", SHOTGUNS),
    Weapon("MAG-7", "weapon_mag7", SHOTGUNS),
    Weapon("M249", "weapon_m249", MACHINE_GUNS),
    Weapon("Negev", "weapon_negev", MACHINE_GUNS),
    Weapon("Galil AR", "weapon_galilar", RIFLES),
    Weapon("FAMAS", "weapon_famas", RIFLES),
    Weapon("AK-47", "weapon_ak47", RIFLES),
    Weapon("M4A4", "weapon_m4a1", RIFLES),
    Weapon("M4A1-S", "weapon_m4a1_silencer", RIFLES),
    Weapon("SG 553", "weapon_sg556", RIFLES),
    Weapon("AUG", "weapon_aug", RIFLES),
    Weapon("SSG 08", "weapon_ssg08", SNIPERS),
    Weapon("AWP", "weapon_awp", SNIPERS),
    Weapon("SCAR-20", "weapon_scar20", SNIPERS),
    Weapon("G3SG1", "weapon_g3sg1", SNIPERS),
]
WEAPON_BY_NAME = {w.name: w for w in WEAPONS}
STARTING_PISTOL = "P2000"   # not an item: always owned

GRENADES = ["HE Grenade", "Flashbang", "Smoke Grenade", "Molotov/Incendiary", "Decoy Grenade"]
ZEUS = "Zeus x27"
PROGRESSIVE_ARMOR = "Progressive Armor"          # 1 kevlar buyable, 2 helmet buyable, 3 free kevlar, 4 free helmet
PROGRESSIVE_KIT = "Progressive Defuse Kit"       # 1 buyable, 2 free
ALLIED_BOT = "Allied Bot"
DISCOUNTS = [f"{c} Discount" for c in CATEGORIES]   # -20 % on a category
KILL_BONUS = "Kill Bonus"                           # +$100 per kill
MONEY_CAP = "Money Cap Increase"                    # +$2000

FILLERS = ["Free Healthshot", "Instant Reload", "Free Grenades", "Free Defuse Kit", "$300"]   # (renamed from "Healthshot", same ID)
HEALTHSHOT = "Healthshot"   # unlocks buying a healthshot, $1000 (chambior 2026-11-30); added after the traps (stable IDs)
HEALTHSHOT_PRICE = 1000
TRAPS = ["Molotov Trap", "Weapon Drop Trap", "Flashbang Trap", "Two-Bullet Magazine Trap"]

# ---------------------------------------------------------------- logic groups

# "assault rifles" in the brief's sense: rifles + auto-snipers
ASSAULT_RIFLES = [w.name for w in WEAPONS if w.category == RIFLES] + ["SCAR-20", "G3SG1"]
# kills with one headshot at range
HEADSHOT_WEAPONS = ["Desert Eagle", "R8 Revolver", "AK-47", "SG 553", "AUG", "M4A4", "M4A1-S",
                    "SCAR-20", "G3SG1", "SSG 08", "AWP"]
SMG_NAMES = [w.name for w in WEAPONS if w.category == SMGS]
SHOTGUN_NAMES = [w.name for w in WEAPONS if w.category == SHOTGUNS]
MG_NAMES = [w.name for w in WEAPONS if w.category == MACHINE_GUNS]
RETAKE_PRIMARIES = SMG_NAMES + SHOTGUN_NAMES + ASSAULT_RIFLES
DEFENSE_PRIMARIES = RETAKE_PRIMARIES + MG_NAMES
CLASSIC_PRIMARIES = ASSAULT_RIFLES + ["SSG 08", "AWP"]
SCOPED = ["SSG 08", "AWP", "SCAR-20", "G3SG1"]
PIERCING = ["AWP", "SSG 08", "AK-47", "M4A4", "M4A1-S", "SG 553", "AUG", "SCAR-20", "G3SG1", "Desert Eagle"]

# ---------------------------------------------------------------- achievements

# A. multi-kills per weapon, in Classic. tier: "ace" (rifles, auto-snipers, AWP), "multi" (the rest),
# "zeus", "single" (knife, HE, molotov)
MULTIKILL_WEAPONS: list[tuple[str, str]] = (
    [(n, "ace") for n in ["Galil AR", "FAMAS", "AK-47", "M4A4", "M4A1-S", "SG 553", "AUG", "SCAR-20", "G3SG1", "AWP"]]
    + [(n, "multi") for n in [STARTING_PISTOL] + [w.name for w in WEAPONS if w.category == PISTOLS]
       + SMG_NAMES + SHOTGUN_NAMES + MG_NAMES + ["SSG 08"]]
    + [(ZEUS, "zeus"), ("Knife", "single"), ("HE Grenade", "single"), ("Molotov/Incendiary", "single")]
)

# maps where a ladder kill is realistic (chambior 2026-11-30): the logic only counts these
LADDER_MAPS = ["Nuke", "Train"]

KILLS_IN_A_ROUND = [1, 2, 3, 4, 5]          # B, in Classic
ROUNDS_WITHOUT_DYING = [5, 10]               # C

# F. misc: (name, requirement key, description). Requirement keys are resolved in rules.py.
MISC_ACHIEVEMENTS: list[tuple[str, str, str]] = [
    ("Double Kill Through Smoke", "smoke", "two kills through a smoke in one round"),
    ("Double Kill While Blind", "flash", "two kills while flashed in one round"),
    ("No-Scope Double Kill", "scoped", "two no-scope kills in one round"),
    ("Wallbang", "play", "a kill through a wall"),
    ("Airborne Kill", "play", "a kill while in the air"),
    ("Ladder Kill", "ladder", "a kill while on a ladder"),
    ("Last-Second Defuse", "ct_defuse", "defuse with less than one second left"),
    ("Win Without Buying", "win", "win a round without buying anything during it"),
    ("Reach the Money Cap", "play", "reach the money cap"),
    ("Variety Hour", "variety", "kills with five different weapons in one round"),
    ("Ballistic", "play", "four kills within fifteen seconds"),
    ("Counter-Counter-Terrorist", "t_bomb", "kill a CT while he defuses"),
    ("Magic Bullet", "play", "a kill with the last bullet of the magazine"),
    ("Ammo Conservation", "piercing", "two kills with one bullet"),
    ("Dead Man Stalking", "play", "a kill with less than 25 HP"),
    ("Short Fuse", "t_plant", "plant the bomb in the first 25 seconds of the round"),
    ("Head Shred Redemption", "play", "five headshots in one round"),
    ("Friendly Firearms", "play", "a kill with a weapon picked up from an enemy"),
    ("Defusus Interruptus", "ct_defuse", "stop defusing to kill an enemy, then finish the defuse"),
]
