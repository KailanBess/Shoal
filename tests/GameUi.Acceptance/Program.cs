using EmulatorHub;
using System.Security.Cryptography;
using System.Text.Json;

if (!OperatingSystem.IsLinux() || args.Length != 4) throw new IOException("Requires the isolated Linux UI fixture.");
string mode = args[0], root = Path.GetFullPath(args[1]), emulator = args[2], report = Path.GetFullPath(args[3]);
if (Path.GetDirectoryName(root) != "/tmp" || !Path.GetFileName(root).StartsWith("shoal-game-ui-", StringComparison.Ordinal) ||
    Store.PortableMode || Store.DataDirectory != Path.Combine(root, "data", "FishBowl"))
    throw new IOException("Refusing a non-fixture product profile.");
string save = Path.Combine(root, "counter.sav");
const string GameId = "0123456789abcdef0123456789abcdef";
string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
void Check(bool condition, string detail) { if (!condition) throw new IOException(detail); }
string checkpoint = Path.Combine(report, "ui-snapshot.json");
if (mode == "seed")
{
    Check(!File.Exists(Store.FileName), "The product profile must be new.");
    File.WriteAllBytes(save, new byte[8192]);
    var game = new GameEntry { Id = GameId, Title = "Shoal original input probe", Path = Path.Combine(root, "counter.gb"),
        EmulatorId = "ui-mgba", LastLaunched = DateTime.UtcNow.ToString("o"), Saves = new(), Tags = new(), Discs = new() };
    GameSaves.Link(game, save, "In-game saves");
    var library = new LibraryData {
        Emulators = new() { new EmulatorProfile { Id = "ui-mgba", Name = "mGBA UI probe", Executable = emulator,
            Arguments = "-C useBios=0 -C skipBios=1 {game}", Extensions = new() { "gb" }, Builds = new(), LaunchProfiles = new() } },
        Games = new() { game }, GameLibraryRoot = Path.Combine(root, "library"),
        Theme = new ThemeSettings { Name = "Twilight", ShowStartupAssistant = false, StartupAssistantPreferenceSet = true,
            ShowGameStorageAssistant = false, GameStorageAssistantPreferenceSet = true, RequirementsStorageAssistantPreferenceSet = true,
            ShowRequirementsStorageAssistant = false, ConfirmBeforeGameLaunch = true, DisableInGameSaveNotifications = true,
            AutoSyncGameFolders = false, CustomizationVersion = 3, FontFamily = "DejaVu Sans", UiScalePercent = 100,
            ShowBanner = true, ShowStatusBar = true, ShowInformationPanel = true, ShowEmulatorIcons = true,
            ListDensity = "Standard", SelectionContrast = "Standard", IconTileShape = "Rounded", AccentColor = "Sunset", LastSeenBuild = "1.34.0" }
    };
    SaveHistory.EnsureData(library);
    Store.Save(library);
    Console.WriteLine(JsonSerializer.Serialize(new { stage = mode, profile = Store.FileName, originalProgramSha256 = Hash(game.Path) }));
    return;
}
var observed = EmulatorHub.Json.Deserialize<LibraryData>(File.ReadAllText(Store.FileName));
var selected = observed.Games.Single(g => g.Id == GameId);
byte expected = mode == "after-b" ? (byte)0x24 : (byte)0x42;
byte[] bytes = File.ReadAllBytes(save);
Check(bytes.Length > 0 && bytes[0] == expected, "Actual emulator SRAM byte differs at " + mode);
int launches = mode == "after-reopen" ? 3 : mode is "after-b" or "after-restore" ? 2 : 1;
Check(selected.LaunchCount == launches, "The product UI must record exactly the expected launches.");
Check(observed.PlaySessions.Count(s => s.GameId == selected.Id && s.EndedAt != null) == launches,
    "The product UI must finish each tracked game session.");
Check(selected.TotalPlaySeconds > 0, "The product must record real elapsed play time.");
string digest = Hash(save);
if (mode == "snapshot")
{
    var snapshot = observed.SaveSnapshots.Single(s => s.GameId == selected.Id && s.Note == "Manual snapshot");
    Check(snapshot.Source == save, "The UI snapshot must preserve the exact linked destination.");
    Check(File.Exists(snapshot.Path) && Hash(snapshot.Path) == digest, "UI snapshot bytes must match the actual full SRAM file.");
    File.WriteAllText(checkpoint, JsonSerializer.Serialize(new { id = snapshot.Id, sha256 = digest }));
}
if (mode is "after-b" or "after-restore" or "after-reopen")
{
    using var saved = JsonDocument.Parse(File.ReadAllText(checkpoint));
    string original = saved.RootElement.GetProperty("sha256").GetString()!;
    Check(mode == "after-b" ? digest != original : digest == original, "Full restored/changed SRAM hash mismatch.");
    if (mode != "after-b") Check(observed.SaveSnapshots.Any(s => s.GameId == selected.Id && s.Pinned && (s.Note ?? "").StartsWith("Before restoring", StringComparison.Ordinal)),
        "UI restoration must retain the pre-restore backup.");
}
if (mode is not ("after-a" or "snapshot" or "after-b" or "after-restore" or "after-reopen")) throw new IOException("Unknown fixture stage.");
Console.WriteLine(JsonSerializer.Serialize(new { stage = mode, firstSramByte = bytes[0], sramBytes = bytes.Length, sha256 = digest,
    launches = selected.LaunchCount, completedSessions = launches, snapshots = observed.SaveSnapshots.Count }));
