using System.Net.Sockets;
using ILRuntime.Runtime.Debugger;
using ILRuntime.Runtime.Debugger.Protocol;

static class LegacyClient
{
    // Exercise the unextended v4 wire format before the Host ever calls ProcessCommands.
    public static void Verify(ILRuntime.Runtime.Enviorment.AppDomain domain, int port, int line)
    {
        using var client = new TcpClient("127.0.0.1", port);
        client.ReceiveTimeout = 3000;
        using var stream = client.GetStream();
        var reader = new BinaryReader(stream);
        var writer = new BinaryWriter(stream);

        void Send(DebugMessageType type, Action<BinaryWriter> payload)
        {
            using var bytes = new MemoryStream();
            using var data = new BinaryWriter(bytes);
            payload(data);
            writer.Write(8 + (int)bytes.Length);
            writer.Write((int)type);
            writer.Write(bytes.ToArray());
        }

        byte[] Receive(DebugMessageType expected)
        {
            while (true)
            {
                int size = reader.ReadInt32() - 8;
                var type = (DebugMessageType)reader.ReadInt32();
                byte[] payload = reader.ReadBytes(size);
                if (type == DebugMessageType.SCThreadStarted) continue;
                if (type != expected) throw new Exception("Unexpected " + type);
                return payload;
            }
        }

        Send(DebugMessageType.CSAttach, _ => {});
        if (!Receive(DebugMessageType.SCAttachResult).SequenceEqual(new byte[] { 0, 4, 0, 0, 0 }))
            throw new Exception("Plugin handshake changed");
        Send(DebugMessageType.CSBindBreakpoint, w =>
        {
            w.Write(17);
            w.Write(false);
            w.Write("Game");
            w.Write("Player");
            w.Write("Update");
            w.Write(line - 1);
            w.Write(line - 1);
            w.Write(true);
            w.Write((byte)BreakpointConditionStyle.WhenTrue);
            w.Write("hp == 41 && Player.Items[0] == 10 && (this.GetHP() % 2 == 1)");
            w.Write(0);
        });
        if (Receive(DebugMessageType.SCBindBreakpointResult)[4] != (byte)BindBreakpointResults.OK)
            throw new Exception("Legacy binding failed");
        var run = Task.Run(() => domain.Invoke("Game.Player", "Tick", null));
        byte[] stop = Receive(DebugMessageType.SCBreakpointHit);
        if (BitConverter.ToInt32(stop) != 17 || stop[^1] != 0) throw new Exception("Condition failed");
        Send(DebugMessageType.CSSetBreakpointCondition, w =>
        {
            w.Write(17);
            w.Write((byte)BreakpointConditionStyle.WhenTrue);
            w.Write("hp != 41");
        });
        Send(DebugMessageType.CSExecute, w => w.Write(BitConverter.ToInt32(stop, 4)));
        if (!run.Wait(3000)) throw new Exception("Plugin resume failed");
        if (!Task.Run(() => domain.Invoke("Game.Player", "Tick", null)).Wait(3000))
            throw new Exception("False condition unexpectedly stopped");
        Console.WriteLine("Legacy plugin conditions passed without ProcessCommands.");
    }
}
