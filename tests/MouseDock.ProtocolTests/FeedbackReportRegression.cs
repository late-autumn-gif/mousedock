using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;

internal static class FeedbackReportRegression
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
            checks++;
        }

        var caps = typeof(HidDiscovery).GetNestedType("HIDP_CAPS", BindingFlags.NonPublic)!;
        Check(Marshal.SizeOf(caps) == 64, "Native HIDP_CAPS layout");
        string? Exclusion(params (string, string)[] ancestry) => HidDiscovery.ExclusionReason(ancestry);
        Check(Exclusion((@"HID\VID_093A&PID_3807", "hidi2c")) != null, "Internal I2C excluded");
        Check(Exclusion((@"HID\VID_093A&PID_3807", ""), (@"ACPI\PNP0C50", "")) != null, "ACPI input excluded");
        Check(Exclusion((@"HID\VID_045E&PID_0000", ""), (@"ROOT\VHF\0000", "vhf")) != null, "Virtual HID excluded");
        Check(Exclusion((@"HID\VID_045E&PID_0000", "HidUsb"), (@"USB\VID_045E&PID_0000", ""), (@"ACPI\PNP0A08", "")) == null,
            "A real USB parent survives ACPI upstream");
        foreach (string id in new[] { "045E&PID_0000", "0000&PID_0000", "06CB&PID_1234", "048D&PID_1234" })
            Check(Exclusion(($"HID\\VID_{id}", ""), ($"USB\\VID_{id}", "")) == null, "Unknown USB IDs survive");
        Check(Exclusion((@"BTHLEDEVICE\ABC", ""), (@"ACPI\PNP0A08", "")) == null, "Bluetooth survives ACPI upstream");

        const string targetId = "instance-selected";
        const string otherId = "instance-other";
        const string path = @"\\?\hid#vid_391d&pid_2a05&mi_01&col02#SERIAL-PRIVATE";
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var scan = new BatteryReplay.Scan(aliases);
        scan.AddCollection(otherId, path + "-second", 0x391D, 0x2A05, "Another receiver", 0xFFFF, 2, 0, 0, 65, false);
        scan.AddCollection(targetId, path, 0x391D, 0x2A05, "VGN Neon75 Air", 0xFFFF, 2, 0, 0, 65, false, 0x0102);
        scan.AddCollection(targetId, path + "-denied", 0x391D, 0x2A05, null, 0, 0, 0, 0, 0, false,
            openError: 5, status: "open-failed");
        var trace = new BatteryReplay.Trace();
        var request = VendorProtocol.BuildNeon75StatusRequest();
        var response = new byte[65];
        response[2] = 87;
        response[10] = 1;
        for (int i = 0; i < 2; i++)
        {
            trace.Add("set-feature", true, raw: request, keep: true);
            trace.Add("get-feature", true, raw: response, keep: true);
        }
        scan.AddQuery(targetId, path, "Neon75Feature", "Charging", "VGN Neon75 Air", 87, trace);
        scan.Detected.Add(new DetectedDevice
        {
            Id = targetId, Name = "VGN Neon75 Air", Transport = "2.4G", Level = 100, Charging = true,
            Dpi = 1600, DpiSettings = new MouseDpiState(0, 1, 3, false, new[] { 800, 1600, 3200 })
        });
        var single = scan.Finish(new[] { targetId });
        var all = scan.Finish(null);
        Check(single.Collections.Length == 2 && all.Collections.Length == 3, "Single mode excludes same-VID/PID sibling");
        Check(single.DpiObservations.Length == 1 && single.DpiObservations[0].Current == 1600 &&
            single.DpiObservations[0].Slots.SequenceEqual(new[] { 800, 1600, 3200 }) &&
            single.DpiObservations[0].Active == 1, "DPI snapshot is bound to the selected instance");
        var query = single.Queries.Single();
        Check(BatteryReplay.Replay(query, single.Collections) is { Percent: 87, Charging: true }, "Replay real parser");
        Check(BatteryReplay.Replay(query with { Samples = trace.Snapshot().Skip(2).ToArray() }, single.Collections).Percent == null,
            "One good reply is insufficient");
        Check(BatteryReplay.Replay(query with { Receiver = "other" }, single.Collections).Percent == null,
            "Replay rejects cross-instance evidence");
        Check(query.Samples.All(sample => sample.At.HasValue), "I/O events have timestamps");

        // 只保留 F7 状态字段，覆盖实机唤醒/休眠和合成的错误序列。
        BatteryReplay.Sample NeonReply(byte percent, byte sleep = 0, byte charge = 0)
        {
            byte[] data = new byte[65];
            data[2] = percent;
            data[4] = sleep;
            data[10] = charge;
            return query.Samples[1] with { Hex = Convert.ToHexString(data) };
        }
        var send = query.Samples[0];
        var awake = NeonReply(100);
        var reported = query with { Status = "Online", ObservedPercent = 100, Samples = [send, awake, send, awake] };
        Check(BatteryReplay.Replay(reported, single.Collections) is { Percent: 100, Charging: false },
            "Two awake F7 100 replies verify the receiver value");
        foreach (var interrupted in new[] { NeonReply(100, 1), NeonReply(0), NeonReply(101),
            awake with { Ok = false }, awake with { Hex = new string('Z', 130) } })
            Check(BatteryReplay.Replay(reported with { Samples = [send, awake, send, interrupted, send, awake] },
                single.Collections).Percent == null, "Interrupted replies do not confirm 100");
        Check(BatteryReplay.Replay(reported with { Samples = [send, NeonReply(87), send, awake, send, awake] },
            single.Collections).Percent == null, "Cable jump during the same transaction is not full");
        Check(BatteryReplay.Replay(reported with { Samples = [send, NeonReply(100, 0, 1), send, awake] },
            single.Collections).Percent == null, "Changing charging flag interrupts confirmation");
        Check(BatteryReplay.Replay(reported with { Samples = [send, NeonReply(100, 1), send, awake, send, awake] },
            single.Collections).Percent == 100, "Wake-up followed by two good replies");
        Check(BatteryReplay.Replay(reported with { Status = "Reported100Unverified" }, single.Collections).Percent == null,
            "A historical rejected jump does not become fresh in replay");
        Check(BatteryReplay.Replay(reported with { Status = "Charging" }, single.Collections).Percent == null,
            "Do not manufacture a charge flag");
        Check(BatteryReplay.Replay(reported with { ObservedPercent = 99 }, single.Collections).Percent == null,
            "Reject an inconsistent reported result");
        Check(BatteryReplay.Replay(reported with { Samples = [send, awake, send with { Ok = false }, send, awake] },
            single.Collections).Percent == null, "Failed request interrupts confirmation");

        var later = new BatteryReplay.Scan(aliases);
        later.AddCollection(targetId, path, 0x391D, 0x2A05, "VGN Neon75 Air", 0xFFFF, 2, 0, 0, 65, false);
        Check(later.Finish(null).Collections[0].Receiver == query.Receiver, "Alias remains stable across rounds");

        var devices = new[]
        {
            new DeviceInfo { Id = targetId, Name = "VGN Neon75 Air", Detail = "391D:2A05", Transport = "2.4G",
                Dpi = 1600, DpiSettings = new MouseDpiState(0, 1, 3, false, new[] { 800, 1600, 3200 }), Millivolts = 4038 },
            new DeviceInfo { Id = "instance-usb", Name = "USB Mouse", Detail = "3837:403E", Transport = "有线", Millivolts = 400 },
            new DeviceInfo { Id = "00:11:22:33:44:55", Name = "Bluetooth 00:11:22:33:44:55", Detail = "001122334455",
                Level = 42, IsStale = true, Transport = "蓝牙" }
        };
        foreach (bool isSingle in new[] { true, false })
        {
            string file = Path.Combine(Path.GetTempPath(), $"mousedock-report-v2-{Guid.NewGuid():N}.zip");
            try
            {
                var capture = isSingle ? single : all;
                var result = FeedbackService.TryExportReport(new AppSettings { SafeMode = true }, devices, file,
                    isSingle ? devices[0] : null, new[] { capture, capture }, cableConnected: true);
                Check(result.Succeeded, "Report export succeeds");
                using var zip = ZipFile.OpenRead(file);
                Check(zip.Entries.Select(entry => entry.FullName).SequenceEqual(new[]
                    { "summary.txt", "report.json", "battery-replay.json", "samples/02.json" }), "ZIP has only v2 evidence");
                string Read(string name) { using var reader = new StreamReader(zip.GetEntry(name)!.Open()); return reader.ReadToEnd(); }
                string manifest = Read("report.json");
                using var json = JsonDocument.Parse(manifest);
                Check(json.RootElement.GetProperty("Schema").GetInt32() == 2 &&
                    json.RootElement.GetProperty("Scope").GetString() == (isSingle ? "single" : "all"), "Schema and scope");
                Check(json.RootElement.GetProperty("Series")[0].GetProperty("Assessment").GetString() ==
                    "repeated-100-unverified" && json.RootElement.GetProperty("UserContext").GetString() == "cable-connected",
                    "Repeated 100% is flagged independently of the cable annotation and charging flag");
                var displayDpi = json.RootElement.GetProperty("DisplaySnapshot")[0];
                Check(displayDpi.GetProperty("Dpi").GetInt32() == 1600 &&
                    displayDpi.GetProperty("DpiSlots")[1].GetInt32() == 1600 &&
                    displayDpi.GetProperty("DpiStatus").GetString() == "captured", "Report includes display DPI snapshot");
                string summaryText = Read("summary.txt");
                var shown = json.RootElement.GetProperty("DisplaySnapshot").EnumerateArray().ToDictionary(e => e.GetProperty("Name").GetString()!, e =>
                    e.TryGetProperty("Millivolts", out var mv) && mv.ValueKind == JsonValueKind.Number ? mv.GetInt32() : (int?)null);
                // 单设备报告的界面快照按约定只含目标设备；全量报告才同时包含无电压和超范围电压的设备。
                Check(shown["VGN Neon75 Air"] == 4038 && summaryText.Contains("4.038 V"), "Display snapshot records validated voltage in range");
                Check(isSingle
                    ? !shown.ContainsKey("USB Mouse") && !summaryText.Contains("0.400")
                    : shown["USB Mouse"] == null && !summaryText.Contains("0.400"),
                    "Display snapshot omits out-of-range voltage and follows report scope");
                using var replay = JsonDocument.Parse(BatteryReplay.ReplayFile(file));
                Check(replay.RootElement.GetProperty("Rounds").GetArrayLength() == 2, "Archive replay processes all rounds");
                Check(!manifest.Contains("00:11:22:33:44:55") && !manifest.Contains("001122334455"), "Bluetooth addresses are redacted");
                Check(manifest.Contains("Bluetooth") != isSingle && manifest.Contains("cached") != isSingle,
                    "Only full report includes the stale Bluetooth snapshot");
                string evidence = Read("battery-replay.json");
                Check(!evidence.Contains("SERIAL-PRIVATE") && !evidence.Contains(targetId), "Physical path and identifier are omitted");
                Check(evidence.Contains("open-failed") && evidence.Contains("MI_01/COL_02"), "Failed interfaces and interface numbers are retained");
                Check(evidence.Contains("DpiObservations") && evidence.Contains("1600"), "Offline replay includes DPI evidence");
            }
            finally { File.Delete(file); }
        }
        string guidedPath = Path.Combine(Path.GetTempPath(), $"mousedock-guided-{Guid.NewGuid():N}.zip");
        try
        {
            var note = new FeedbackService.PhaseNote("接入充电线后", "用户填写型号", "USB 有线", 37, "未知", DateTimeOffset.UtcNow);
            var phase = new FeedbackService.AdaptationPhase(BatteryReplay.EntryName, note, null, true, new[] { query.Receiver });
            var result = FeedbackService.TryExportReport(new AppSettings(), devices, guidedPath, devices[0],
                new[] { single }, phases: new[] { phase });
            Check(result.Succeeded && result.MailSubject!.Contains(note.Model), "Guided feedback subject");
            using var archive = ZipFile.OpenRead(guidedPath);
            using var manifest = JsonDocument.Parse(archive.GetEntry("report.json")!.Open());
            var item = manifest.RootElement.GetProperty("AdaptationPhases")[0];
            Check(manifest.RootElement.GetProperty("Schema").GetInt32() == 3 &&
                archive.GetEntry(item.GetProperty("Entry").GetString()!) != null, "Phase resolves to archived sample");
            Check(item.GetProperty("User").GetProperty("ReferencePercent").GetInt32() == 37 &&
                item.GetProperty("User").GetProperty("PowerState").GetString() == "未知", "Reference stays separate from observed state");
            using var replay = JsonDocument.Parse(BatteryReplay.ReplayFile(guidedPath));
            Check(replay.RootElement.GetProperty("Results")[0].GetProperty("Percent").GetInt32() == 87, "Guided reports support offline replay");
        }
        finally { File.Delete(guidedPath); }
        VerifyZowieCache(Check);
        return checks;
    }

    private static void VerifyZowieCache(Action<bool,string> check)
    {
        const string id = "instance-zowie-private";
        var scan = new BatteryReplay.Scan();
        scan.AddCollection(id,"out",0x04A5,0x800A,"ZOWIE",0xFF03,1,0,16,0,false,reportIds:"IN[] OUT[08] FEATURE[]");
        scan.AddCollection(id,"in",0x04A5,0x800A,"ZOWIE",0xFF04,1,16,0,0,false,reportIds:"IN[09] OUT[] FEATURE[]");
        var trace = new BatteryReplay.Trace();
        foreach (var (cmd,hex) in new (byte,string)[]{(0x40,"09851100C8"),(0x25,"092526C8"),
            (0x15,"09018200C8"),(0x25,"092526C8")})
        {
            trace.Add("zowie-request",true,cmd,ZowieProtocol.Request(ZowieProtocol.Dw,cmd),keep:true);
            trace.Add("zowie-response",true,cmd,Convert.FromHexString(hex.PadRight(32,'0')),keep:true);
        }
        scan.AddQuery(id,null,ZowieProtocol.Reader,"Online","ZOWIE DW",-1,trace);
        scan.Detected.Add(new DetectedDevice { Id=id, Name="ZOWIE DW", Transport="2.4G", Connected=true,
            Level=-1, CachedCentivolts=386, BatteryBand="3.86V", IsStale=true });
        var display = new DeviceInfo { Id=id, Name="ZOWIE U2-DW", Detail="04A5:800A", Level=-1,
            IsStale=true, CachedCentivolts=386, BatteryBand="≈高" };
        string path = Path.Combine(Path.GetTempPath(), $"mousedock-zowie-{Guid.NewGuid():N}.zip");
        try
        {
            var exported = FeedbackService.TryExportReport(new AppSettings(),new[]{display},path,display,
                new[]{scan.Finish([id])},cableConnected:false);
            check(exported.Succeeded,"DW report export");
            using var zip = ZipFile.OpenRead(path);
            using var summary = new StreamReader(zip.GetEntry("summary.txt")!.Open());
            var text = summary.ReadToEnd();
            check(text.Contains("接收器缓存 ≈高") && text.Contains("接收器缓存 3.86V") &&
                !text.Contains("系统读数") && !text.Contains(id),"DW report separates voltage, display band and identity");
            using var manifest = JsonDocument.Parse(zip.GetEntry("report.json")!.Open());
            check(manifest.RootElement.GetProperty("Series").GetArrayLength()==0,
                "Cached DW voltage cannot enter measured capacity history");
            using var replay = JsonDocument.Parse(BatteryReplay.ReplayFile(path));
            var result = replay.RootElement.GetProperty("Results")[0];
            check(result.GetProperty("BatteryBand").GetString()=="3.86V" &&
                result.GetProperty("Percent").ValueKind==JsonValueKind.Null &&
                result.GetProperty("Charging").ValueKind==JsonValueKind.Null &&
                result.GetProperty("ValueKind").GetString()=="receiver-cached-voltage","DW archive replay");
        }
        finally { File.Delete(path); }
    }
}
