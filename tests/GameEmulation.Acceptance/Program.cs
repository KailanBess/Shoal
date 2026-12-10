using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using EmulatorHub;

if (!OperatingSystem.IsLinux()) throw new Exception("Disposable Linux display required");
string root = Path.GetFullPath(args[0]);
string emulatorPath = args[1];
string report = Path.GetFullPath(args[2]);
string rom = Path.Combine(root, "counter.gb"), save = Path.Combine(root, "counter.sav");
var emulator = new EmulatorProfile { Id="probe", Name="mGBA probe", Executable=emulatorPath, Arguments="-C useBios=0 -C skipBios=1 {game}", Extensions=new(){"gb"}, Builds=new(), LaunchProfiles=new() };
var game = new GameEntry { Id="originalcounter", Title="Shoal original input probe", Path=rom, EmulatorId="probe" };
var library = new LibraryData { Emulators=new(){emulator}, Games=new(){game}, GameLibraryRoot=Path.Combine(root,"library") };
var observations = new List<string>();
async Task<string> Tool(params string[] arguments) {
    var start = new ProcessStartInfo("xdotool") { UseShellExecute=false, RedirectStandardOutput=true };
    foreach (string argument in arguments) start.ArgumentList.Add(argument);
    using var p = Process.Start(start)!;
    try { await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20)); }
    catch { if(!p.HasExited) p.Kill(true); throw; }
    if (p.ExitCode != 0) throw new Exception("xdotool failed: " + string.Join(" ", arguments));
    return await p.StandardOutput.ReadToEndAsync();
}
async Task Launch(string key, bool testRestoreGuard=false) {
    // Use the product's real launch validation, substitutions and Linux options.
    // Process hosting here is test code; MainWindow/LivingRoom UI is not exercised.
    var plan = GamePlay.Prepare(library, game);
    var info = new ProcessStartInfo(plan.Program) { UseShellExecute=false, WorkingDirectory=plan.WorkingDirectory };
    foreach (string a in plan.Arguments) info.ArgumentList.Add(a);
    if(plan.Environment != null) foreach(var item in plan.Environment) info.Environment[item.Key]=item.Value;
    using var process = Process.Start(info)!;
    Platform.ProcessesChanged();
    try {
        await Task.Delay(3000);
        if(process.HasExited) throw new Exception("Emulator exited before input");
        string emulatorWindow = (await Tool("search","--sync","--onlyvisible","--limit","1","--pid",process.Id.ToString(),"--name","SHOAL PROBE")).Trim();
        if(!ulong.TryParse(emulatorWindow,out _)) throw new Exception("Emulator window not found");
        await Tool("windowactivate","--sync",emulatorWindow);
        if(testRestoreGuard) {
            var openSaveHash = SHA256.HashData(File.ReadAllBytes(save));
            bool refused=false;
            try { SaveHistory.Restore(library, library.SaveSnapshots[0], CancellationToken.None); }
            catch(IOException) { refused=true; }
            if(!refused) throw new Exception("Product allowed restore with emulator open");
            if(!openSaveHash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(save)))) throw new Exception("Refused restore changed the active save");
            observations.Add("product restore refused while real emulator was open");
        }
        if(key.Length>0) { await Tool("keydown",key); await Task.Delay(1500); await Tool("keyup",key); }
        await Task.Delay(1000);
        string window = (await Tool("getactivewindow")).Trim();
        if(!ulong.TryParse(window,out _)) throw new Exception("Invalid active emulator window");
        var capture = new ProcessStartInfo("import") { UseShellExecute=false };
        foreach(string a in new[]{"-window","root",Path.Combine(report,key=="x"?"input-a.png":key=="z"?"input-b.png":"restored-reopen.png")}) capture.ArgumentList.Add(a);
        using(var screenshot=Process.Start(capture)!) {
            try { await screenshot.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15)); }
            catch { if(!screenshot.HasExited) screenshot.Kill(true); throw; }
            if(screenshot.ExitCode!=0) throw new Exception("Emulator screenshot failed");
        }
        await Tool("key","--clearmodifiers","ctrl+q");
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        if(process.ExitCode!=0) throw new Exception("Unclean emulator exit");
    } finally {
        if(!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(); }
        Platform.ProcessesChanged();
    }
}
void Check(byte expected) {
    var bytes = File.Exists(save) ? File.ReadAllBytes(save) : Array.Empty<byte>();
    Console.WriteLine("SRAM length="+bytes.Length+", first="+(bytes.Length>0?bytes[0].ToString():"missing"));
    if(bytes.Length==0||bytes[0]!=expected) throw new Exception("SRAM byte mismatch, wanted "+expected);
}
await Launch("x"); Check(0x42);
observations.Add("real emulated A input persisted 0x42 after clean exit");
var snapshot = SaveHistory.Capture(library,game,save,"In-game saves",false,CancellationToken.None);
var before = SHA256.HashData(File.ReadAllBytes(save));
await Launch("z",true); Check(0x24);
observations.Add("real emulated B input persisted 0x24 after clean exit");
SaveHistory.Restore(library,snapshot,CancellationToken.None);
if(!before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(save)))) throw new Exception("Restore hash mismatch");
if(!library.SaveSnapshots.Any(s=>s.Pinned && s.Note.StartsWith("Before restoring"))) throw new Exception("Pre-restore backup missing");
await Launch(""); Check(0x42);
observations.Add("product snapshot restore retained full hash, pre-restore backup, and 0x42 after real emulator reboot");
File.WriteAllText(Path.Combine(report,"result.json"),JsonSerializer.Serialize(new { status="passed", observations, scope="FishBowl launch planning and save APIs; real mGBA; synthetic X11 keyboard; no UI launch/restore, installed Shoal, physical gamepad, audio or commercial gameplay/rendering qualification" }));


