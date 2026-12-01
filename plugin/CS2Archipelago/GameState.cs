using System.Text.Json;

namespace CS2Archipelago;

/// What survives a map change or a restart: items received (in order, with the index the room
/// gave them, so a reconnection does not apply them twice) and locations done.
internal sealed class GameState
{
    public int ItemIndex { get; set; }                       // number of items already applied
    public List<string> Items { get; set; } = new();
    public HashSet<string> Checked { get; set; } = new();
    public int Money { get; set; } = 800;                    // brief 4.6: start with $800
    public List<string> Arsenal { get; set; } = new();      // weapons held at the last round end (alive)
    public int ArmorValue { get; set; }
    public bool Helmet { get; set; }
    public string StartPistol { get; set; } = "weapon_hkp2000";
    public bool AlliesEnabled { get; set; } = true;
    public int BotDifficulty { get; set; } = 3;              // 0 easy, 1 normal, 2 hard, 3 expert (!apdifficulty)          // toggled in the menu (brief 4.5)
    public string CurrentMap { get; set; } = "";
    public string CurrentScenario { get; set; } = "";
    public int SurvivalKills { get; set; }
    public int RoundsAlive { get; set; }
    public string Seed { get; set; } = "";
    /// The next spawn gives the saved money and arsenal back (map change, restart, halftime). Kept in the
    /// state: a hot reload in the middle of a restart lost it, and the player was back to $800.
    public bool RestorePending { get; set; } = true;                   // the seed this state belongs to (hand-off file)                     // rounds survived in a row (C), kept through a reload                  // kept through a plugin reload (deploy)

    private string _path = "";

    /// A new seed: everything back to the start, same file.
    public GameState Fresh()
    {
        // the player's settings stay: bot difficulty, allies on or off, starting pistol choice
        var s = new GameState { _path = _path, BotDifficulty = BotDifficulty, AlliesEnabled = AlliesEnabled };
        s.Save();
        return s;
    }

    public static GameState Load(string path)
    {
        GameState s;
        try { s = File.Exists(path) ? JsonSerializer.Deserialize<GameState>(File.ReadAllText(path)) ?? new() : new(); }
        catch { s = new(); }
        s._path = path;
        return s;
    }

    public void Save()
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, _path, overwrite: true);
    }

    public int Count(string item) => Items.Count(i => i == item);
    public bool Has(string item) => Items.Contains(item);
}
