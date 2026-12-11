using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.SonyMdrBattery;

internal static class SonyMdrBatteryRegression
{
    internal static async Task<int> Run()
    {
        int checks = 0;
        void Check(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException("Sony MDR: " + detail);
            checks++;
        }

        Check(Models.Count == 35 && Models.Select(m => m.Name).Distinct().Count() == 35, "thirty-five exact models");
        foreach (var model in Models)
        {
            Check(Find("Sony " + model.Name) == model && Find(model.Name + " Adapter") == null, model.Name + " exact model recognition");
            Check(MayRead(true, false, true, true, true, -1, model) &&
                !MayRead(true, true, true, true, true, -1, model) &&
                !MayRead(true, false, false, true, true, -1, model) &&
                !MayRead(true, false, true, false, true, -1, model) &&
                !MayRead(false, false, true, true, true, -1, model) &&
                !MayRead(true, false, true, true, false, -1, model) &&
                !MayRead(true, false, true, true, true, 85, model), model.Name + " access preconditions");
            byte[] power = model.Earbuds ? [0x11, 1, 76, 0, 80, 0] : [0x11, 0, 76, 0];
            Check(Decode(model, power, 0x11, power[1]) is { Level: 76, ChargingKnown: true, Charging: false } result &&
                result.Model == "Sony " + model.Name, model.Name + " exact reported name and battery");
        }

        Check(Find("WH-ULT900N")?.Name == "ULT WEAR" && Find("WF-LS900N")?.Name == "LinkBuds S" &&
            Find("WF-LS910N")?.Name == "LinkBuds Fit" && Find("WF-L900")?.Name == "LinkBuds" &&
            Find("Sony") == null, "only documented aliases");
        var headset = Find("WH-1000XM5");
        var buds = Find("WF-1000XM5");
        byte[] captured = Convert.FromHexString("3E0C010000000423000F00433C");
        var capturedFrame = TakeFrame(captured.ToList());
        Check(capturedFrame is { Type: 0x0C, Sequence: 1 } &&
            Decode(headset, capturedFrame.Value.Payload, 0x23, 0) is { Level: 15 }, "public WH-1000XM5 15% capture");
        Check(Decode(buds, [0x23, 9, 61, 1, 0, 0, 20], 0x23, 9) is { Level: 61, Charging: true } &&
            Decode(buds, [0x11, 1, 0xFF, 0, 70, 0], 0x11, 1) is { Level: 70 }, "one online earbud");
        Check(Decode(headset, [0x23, 0, 100, 3], 0x23, 0)?.Status == ReferenceBatteryProtocol.State.Full &&
            Decode(headset, [0x23, 0, 0, 0], 0x23, 0)?.Level == 0, "full and empty boundaries");
        Check(new byte[][] { [0x23, 0, 101, 0], [0x23, 0, 60, 2], [0x23, 0, 60], [0x11, 0, 60, 0] }
            .All(p => Decode(headset, p, 0x23, 0) == null), "wrong command, status, length, level");
        Check(Decode(buds, [0x23, 1, 0, 0, 255, 0], 0x23, 1) == null &&
            Decode(buds, [0x23, 2, 75, 0], 0x23, 2) == null, "no online earbud or charger case substitution");

        byte[] message = Encode(0x0C, 1, [0x23, 1, 0x3C, 0, 0x3E, 0]);
        Check(message.Zip(message.Skip(1)).Count(pair => pair.First == 0x3D && pair.Second is 0x2C or 0x2E) == 2,
            "reserved bytes are escaped");
        var pending = new List<byte>([0x7F, 0x3C, .. message[..5]]);
        Check(TakeFrame(pending) == null && pending.Count == 5, "stream retains a partial frame");
        pending.AddRange(message[5..]);
        Check(TakeFrame(pending)?.Payload[4] == 0x3E && pending.Count == 0, "stream reassembles an escaped frame");
        var corrupt = captured.ToArray(); corrupt[^2] ^= 0x80;
        var overreported = captured.ToArray(); overreported[6]++;
        byte[] invalidEscape = [0x3E, 0x3D, 0x31, 0x3C];
        pending = [.. corrupt, .. overreported, .. invalidEscape, .. captured];
        Check(TakeFrame(pending)?.Payload[2] == 15 && pending.Count == 0, "bad frames are rejected before a valid one");

        var responses = new Queue<byte[]>();
        var requests = new List<(byte Type, byte Sequence, byte[] Payload)>();
        Task Send(byte[] bytes, CancellationToken stop)
        {
            var message = TakeFrame(bytes.ToList())!.Value;
            requests.Add(message);
            if (message.Type == 0x0C)
            {
                bool info = message.Payload[0] == 0;
                byte receiveSequence = info ? (byte)0 : (byte)1;
                responses.Enqueue([.. Encode(1, (byte)(1 - receiveSequence), []),
                    .. Encode(0x0C, receiveSequence, info ? [1, 0, 2, 0, 0, 1, 0, 0] : [0x23, 1, 76, 0, 85, 1])]);
            }
            return Task.CompletedTask;
        }
        Task<byte[]> Receive(CancellationToken _) => Task.FromResult(responses.Dequeue());
        var sample = await ReadSessionAsync(buds, Send, Receive, CancellationToken.None);
        Check(sample is { Level: 76, Charging: true } && requests.Count == 4 &&
            requests[0].Payload.AsSpan().SequenceEqual(new byte[] { 0, 0 }) &&
            requests[2].Payload.AsSpan().SequenceEqual(new byte[] { 0x22, 1 }) &&
            requests[2].Sequence == 1 && requests[3].Type == 1 && requests[3].Sequence == 0,
            "newer earbud handshake, reply acknowledgement and live battery query");

        var legacyCommands = new List<byte>();
        var legacyResponses = new Queue<byte[]>();
        Task LegacySend(byte[] bytes, CancellationToken _)
        {
            var frame = TakeFrame(bytes.ToList())!.Value;
            if (frame.Type != 0x0C) return Task.CompletedTask;
            legacyCommands.Add(frame.Payload[0]);
            legacyResponses.Enqueue(Encode(0x0C, 0, frame.Payload[0] == 0 ? [1, 0, 0x70, 0] : [0x11, 0, 52, 0]));
            return Task.CompletedTask;
        }
        Check(await ReadSessionAsync(Find("WH-1000XM2"), LegacySend, _ => Task.FromResult(legacyResponses.Dequeue()),
            CancellationToken.None) is { Level: 52 } && legacyCommands.SequenceEqual(new byte[] { 0, 0x10 }),
            "old handshake never receives the newer battery opcode");
        using var stop = new CancellationTokenSource(40);
        var commandsWithoutHandshake = new List<byte>();
        var timedOut = await ReadSessionAsync(headset, (bytes, _) =>
        {
            commandsWithoutHandshake.Add(TakeFrame(bytes.ToList())!.Value.Payload[0]);
            return Task.CompletedTask;
        }, async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return [];
        }, stop.Token);
        Check(timedOut == null && commandsWithoutHandshake.SequenceEqual(new byte[] { 0 }),
            "no battery command if the handshake times out");
        return checks;
    }
}
