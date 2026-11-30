using Avalonia.Controls;
using Shoal.Utilities.Core;
using System.Globalization;

namespace Shoal.Utilities;

public sealed partial class UtilityWindow
{
    private void Inventory()
    {
        var data = Store<DeviceRecord>("inventory-v1.json", DeviceRecord.Valid);
        var saved = new ListBox { Height = 170 };
        var name = Input("Device name", 150); var serial = Input("Serial number", 200); var receipt = Input("Receipt file — linked, never copied into records"); receipt.IsReadOnly = true;
        var warranty = Input("Warranty end: yyyy-MM-dd, or leave blank", 10); var maintenance = Input("Maintenance due: yyyy-MM-dd, or leave blank", 10);
        var reminders = Text("");
        void Remind()
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            reminders.Text = $"Maintenance due: {data.Records.Count(d => d.Maintenance <= today)} · Warranties ending in 30 days: {data.Records.Count(d => d.Warranty >= today && d.Warranty <= today.AddDays(30))}";
        }
        void Reload(int selected = -1) { saved.ItemsSource = data.Records.Select(d => d.Name).ToArray(); saved.SelectedIndex = selected; Remind(); }
        void Read()
        {
            var item = saved.SelectedIndex >= 0 ? data.Records[saved.SelectedIndex] : null;
            name.Text = item?.Name ?? ""; serial.Text = item?.Serial ?? ""; receipt.Text = item?.Receipt ?? "";
            warranty.Text = item?.Warranty?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
            maintenance.Text = item?.Maintenance?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
        }
        saved.SelectionChanged += (_, _) => Read();
        DateOnly? Date(TextBox input) => string.IsNullOrWhiteSpace(input.Text) ? null : DateOnly.ParseExact(input.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        body.Children.Add(reminders); body.Children.Add(saved);
        foreach (var control in new Control[] { Text("Device"), name, Text("Serial number"), serial, Text("Receipt reference"), receipt, warranty, maintenance }) body.Children.Add(control);
        body.Children.Add(Actions(
            Action("New", () => Do(() => { saved.SelectedIndex = -1; Read(); })),
            Action("Link receipt…", async () => { var files = await PickFiles("Link a receipt"); if (files.Length != 0) receipt.Text = Paths.Regular(files[0]); }),
            Action("Clear receipt", () => Do(() => receipt.Text = "")),
            Action("Save", () => Do(() =>
            {
                int index = saved.SelectedIndex;
                var item = new DeviceRecord(name.Text?.Trim() ?? "", serial.Text?.Trim() ?? "", receipt.Text ?? "", Date(warranty), Date(maintenance)) { Extra = index >= 0 ? data.Records[index].Extra : null };
                var next = data.Records.ToList(); if (index < 0) { index = next.Count; next.Add(item); } else next[index] = item;
                data.Save(next); Reload(index); status.Text = "Device record saved. Receipt contents were not copied.";
            })),
            Action("Delete record…", async () =>
            {
                int index = saved.SelectedIndex; if (index < 0) throw new InvalidOperationException("Select a device.");
                if (!await Confirm("Delete device record?", data.Records[index].Name + "\nThe linked receipt file will be kept.")) return;
                data.Save(data.Records.Where((_, i) => i != index)); Reload(); Read(); status.Text = "Device record removed; receipt retained.";
            })));
        Reload();
        var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        timer.Tick += (_, _) => Remind(); timer.Start(); Closed += (_, _) => timer.Stop();
    }
}
