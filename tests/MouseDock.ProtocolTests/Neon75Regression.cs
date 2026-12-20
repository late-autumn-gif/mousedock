using MouseDock.Services.Detection;
using MouseDock.Models;

internal static class Neon75Regression
{
    internal static int Run()
    {
        int checks=0;
        void Check(bool value,string message) { checks++; if(!value) throw new Exception(message); }
        var request=VendorProtocol.BuildNeon75StatusRequest();
        Check(request.Length==65 && request[0]==0 && request[1]==0xF7 && request[8]==8,"Exact official F7 Feature request with report ID");
        Check(request.Skip(1).Sum(b=>(int)b)==255 && request.Skip(9).All(b=>b==0),"Official seven-byte command checksum and zero padding");
        Check(VendorProtocol.IsNeon75StatusChannel(0x391D,0x2A05,0xFFFF,2,65),"Exact live receiver and Feature collection");
        Check(!VendorProtocol.IsNeon75StatusChannel(0x391D,0x2A05,0xFFFF,1,65),"Never send this query to the input collection");
        Check(!VendorProtocol.IsNeon75StatusChannel(0x391D,0x2A05,0xFFFF,2,64),"Require Windows report-ID-inclusive length");
        Check(!VendorProtocol.IsNeon75StatusChannel(0x391D,0x2A06,0xFFFF,2,65),"Do not generalize the protocol to another PID");
        var frame=Convert.FromHexString("0000520000010101000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000");
        Check(VendorProtocol.TryParseNeon75Status(frame,out int level,out bool charging) && level==82 && !charging,"Captured physical Neon75 response gives 82 percent");
        frame[3]=1;
        Check(VendorProtocol.TryParseNeon75Status(frame,out level,out charging) && !charging,"Do not mistake payload byte2 for the official charging byte9");
        frame[10]=1;
        Check(VendorProtocol.TryParseNeon75Status(frame,out level,out charging) && charging,"Official charging byte9 is propagated");
        frame[4]=1;
        Check(!VendorProtocol.TryParseNeon75Status(frame,out _,out _),"A sleeping receiver is not a fresh reading");
        frame[4]=0;
        foreach(byte percent in new byte[]{1,82,100})
        {
            frame[2]=percent;
            Check(VendorProtocol.TryParseNeon75Status(frame,out level,out _) && level==percent,"Valid percentage "+percent);
        }
        foreach(byte percent in new byte[]{0,101,255})
        {
            frame[2]=percent;
            Check(!VendorProtocol.TryParseNeon75Status(frame,out _,out _),"Do not default an empty/invalid field to 100");
        }
        Check(!VendorProtocol.TryParseNeon75Status(new byte[65],out _,out _),"All-zero Feature buffer is not a real percentage");
        Check(!VendorProtocol.TryParseNeon75Status(request,out _,out _),"An echoed query is not a status reading");
        foreach(int length in new[]{0,4,64,66})
            Check(!VendorProtocol.TryParseNeon75Status(new byte[length],out _,out _),"Reject wrong length "+length);
        frame[2]=82;frame[10]=2;
        Check(!VendorProtocol.TryParseNeon75Status(frame,out _,out _),"Reject unknown charging flag");
        var history = new VendorProtocol.Neon75BatteryHistory();
        Check(history.TryAccept(70, 1000), "Accept the initial unplugged reading");
        Check(!history.TryAccept(90, 59000) && history.Level == 70, "Reject the measured 20-point cable jump");
        Check(!history.TryAccept(91, 400000) && history.Level == 70, "A persistent elevated plateau is not confirmation");
        Check(history.TryAccept(71, 401000) && history.Level == 71, "Resume after the reported level returns near its baseline");
        Check(history.TryAccept(72, 435000), "Keep ordinary small changes");
        Check(!history.TryAccept(100, 440000) && history.Level == 72, "Do not publish unverified full status");
        Check(history.TryAccept(95, 700000), "Allow a higher battery value after a long observation gap");
        var other = new VendorProtocol.Neon75BatteryHistory();
        Check(other.TryAccept(90, 59000), "Do not borrow another receiver's reading history");
        var full = new VendorProtocol.Neon75BatteryHistory();
        Check(full.TryAccept(100, 0) && full.TryAccept(100, 30000), "Confirmed receiver 100 is allowed on startup");
        Check(full.TryAccept(99, 60000) && full.TryAccept(100, 90000), "99 to 100 is a normal step");
        Check(!full.TryAccept(101, 100000) && !full.TryAccept(0, 100000), "Invalid data cannot replace the previous level");
        foreach (int lower in new[] { 86, 87, 98 })
        {
            var cable = new VendorProtocol.Neon75BatteryHistory();
            Check(cable.TryAccept(lower, 0), "Unplugged baseline");
            for (int n = 1; n <= 8; n++)
                Check(!cable.TryAccept(100, n * 30000) && cable.Level == lower, "Repeated cable plateau stays stale");
            Check(cable.TryAccept(lower + 1, 250000), "Recovery after cable removal");
            Check(cable.TryAccept(100, 500000), "New baseline after observation gap");
        }
        var cache = new Dictionary<string, int> { ["a"] = 100, ["b"] = 87, ["c"] = 0 };
        Check(VendorProtocol.Neon75CachedLevel(cache, "a") == -1, "Do not revive an unverified legacy 100");
        Check(VendorProtocol.Neon75CachedLevel(cache, "b") == 87, "Keep a previous normal value for stale fallback");
        Check(VendorProtocol.Neon75CachedLevel(cache, "c") == -1, "Legacy zero is unavailable for F7");
        cache["a:neon75-f7-v2"] = 100;
        Check(VendorProtocol.Neon75CachedLevel(cache, "a") == 100 && VendorProtocol.Neon75CachedLevel(cache, "d") == -1,
            "Only the same instance may reuse a confirmed F7 value after restart");
        var bucket = new HidDiscovery.Bucket
        {
            Vid = 0x391D, Pid = 0x2A05, InstanceId = "test-neon",
            Product = "VGN Neon75 Air 2.4G Dongle", Kind = DeviceKind.Keyboard, Battery = 100
        };
        var detected = bucket.ToDevice();
        Check(detected is { Level: 100, Charging: false, ChargeFull: false, IsStale: false, Kind: DeviceKind.Keyboard },
            "Production discovery keeps the reported 100 separate from charging completion");
        var device = new DeviceInfo { Connected = true, Level = detected!.Level, ChargeFull = detected.ChargeFull };
        Check(device.LevelText == "100%" && device.CompactLevelText == "100" && !device.IsFullActive,
            "Full and compact displays show 100 without a full-charge alert");
        bucket.ReadStale = true;
        Check(bucket.ToDevice() is { Level: 100, IsStale: true }, "Last accepted 100 stays stale after sleep");
        var replies = new VendorProtocol.Neon75Replies();
        var sleep = new byte[65];
        sleep[2] = 100; sleep[4] = 1;
        Check(!replies.ConfirmSleep(sleep), "One sleep frame is insufficient");
        replies.Interrupted();
        Check(!replies.ConfirmSleep(sleep) && replies.ConfirmSleep(sleep), "Consecutive sleep frames required");
        foreach (var (index, value) in new[] { (0,1), (1,1), (2,101), (4,2), (10,2) })
        {
            var bad = sleep.ToArray();
            bad[index] = (byte)value;
            Check(!replies.ConfirmSleep(bad) && !replies.ConfirmSleep(sleep), "Reject invalid sleep field " + index);
        }
        Check(!replies.ConfirmSleep(sleep[..64]) && !replies.ConfirmSleep(new byte[65]), "Timeout is not sleep");
        Check(!replies.ConfirmSleep(sleep) && !replies.Confirm(100, false) && !replies.ConfirmSleep(sleep),
            "Awake reply interrupts sleep confirmation");
        Check(!replies.Confirm(100,false) && replies.Confirm(99,false), "First lower reading after wake");
        Check(full.TryAccept(98, 102000) && full.Level == 98, "Decline replaces 100 without a cache reset");
        bucket.Sleeping = true;
        var source = new AutoDetectSource();
        var asleep = source.UpdateFromDetection([bucket.ToDevice()!]).Single();
        Check(asleep is { IsSleeping: true, IsStale: true, LevelText: "100%", ValueOpacity: 0.45, StatusText: "已连接" },
            "Keep the last reading dimmed through detection and merge");
        bucket.Battery = -1;
        Check(source.UpdateFromDetection([bucket.ToDevice()!]).Single() is
            { IsSleeping: true, LevelText: "—", ValueOpacity: 0.45 }, "No history means unknown while sleeping");
        bucket.Sleeping = bucket.ReadStale = false;
        bucket.Battery = 98;
        Check(source.UpdateFromDetection([bucket.ToDevice()!]).Single() is
            { Level: 98, ValueOpacity: 1, IsSleeping: false, IsStale: false }, "Wake updates the same device");
        return checks;
    }
}
