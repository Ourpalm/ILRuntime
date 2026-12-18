using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using ILRuntime.Runtime.Intepreter;

namespace ILRuntime.Runtime.Debugger
{
    // The legacy attach payload is empty. Only CLI clients exchange this extension.
    public static class CliProtocol
    {
        public const int Version = 0x494c4302;
        public const int EvaluationVersion = 1;
        public enum Op : byte { Eval, Children, Release, ReleaseAll, Inspect, Context, Metadata, Execute, Expand }

        public static string StopToken(string session, int generation, int thread, int frame)
        {
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(
                    FormattableString.Invariant($"{session}/{generation}/{thread}/{frame}"))));
        }

        enum Kind : byte { Null, String, Integer, Boolean, Array, Record }

        // Only closed diagnostic projections cross this boundary, never inspected objects.
        internal static void WriteDiagnostic(BinaryWriter w, object value)
        {
            switch (value)
            {
                case null: w.Write((byte)Kind.Null); return;
                case string text: w.Write((byte)Kind.String); w.Write(text); return;
                case bool flag: w.Write((byte)Kind.Boolean); w.Write(flag); return;
                case short _: case ushort _: case int _: case long _:
                    w.Write((byte)Kind.Integer); w.Write(Convert.ToInt64(value)); return;
                case Array items:
                    w.Write((byte)Kind.Array);
                    w.Write(items.Length);
                    foreach (var item in items) WriteDiagnostic(w, item);
                    return;
                default:
                    var props = value.GetType().GetProperties();
                    w.Write((byte)Kind.Record);
                    w.Write(props.Length);
                    foreach (var prop in props)
                    {
                        w.Write(prop.Name);
                        WriteDiagnostic(w, prop.GetValue(value, null));
                    }
                    return;
            }
        }

        public static object ReadDiagnostic(BinaryReader r)
        {
            switch ((Kind)r.ReadByte())
            {
                case Kind.Null: return null;
                case Kind.String: return r.ReadString();
                case Kind.Integer: return r.ReadInt64();
                case Kind.Boolean: return r.ReadBoolean();
                case Kind.Array:
                    var items = new object[r.ReadInt32()];
                    for (int i = 0; i < items.Length; i++) items[i] = ReadDiagnostic(r);
                    return items;
                case Kind.Record:
                    var fields = new Dictionary<string, object>();
                    for (int n = r.ReadInt32(); n > 0; n--) fields.Add(r.ReadString(), ReadDiagnostic(r));
                    return fields;
                default: throw new InvalidDataException("Unknown diagnostic value.");
            }
        }

        // DebugSocket sends through a fixed 64 KiB buffer. Only CLI frames are segmented.
        public static void Send(DebugSocket socket, DebugMessageType kind, MemoryStream data)
        {
            var block = new byte[60 * 1024];
            for (int i = 0; i < data.Position;)
            {
                int n = (int)Math.Min(block.Length - 1, data.Position - i);
                Buffer.BlockCopy(data.GetBuffer(), i, block, 1, n);
                i += n;
                block[0] = (byte)(i == data.Position ? 1 : 0);
                socket.Send(kind, block, n + 1);
            }
        }

        public sealed class Receiver
        {
            MemoryStream data = new MemoryStream();
            public byte[] Read(byte[] block)
            {
                if (block[0] > 1) throw new InvalidDataException("Invalid CLI block.");
                data.Write(block, 1, block.Length - 1);
                if (block[0] == 0) return null;
                var bytes = data.ToArray();
                data.Dispose();
                data = new MemoryStream();
                return bytes;
            }
        }
    }

    public partial class DebugService
    {
        [ThreadStatic] static bool evaluatingCli;
        internal static bool CollectCliFrames => evaluatingCli;
        readonly object cliGate = new object();
        readonly Queue<Action> cliRequests = new Queue<Action>();
        volatile int commandThread;
        volatile DebuggerEvaluation cli;
        internal bool CliEnabled => commandThread != 0;

        internal bool CheckCondition(ILIntepreter interpreter, StackFrameInfo frame, DebugExpression expression, Protocol.UsingInfo[] imports)
        {
            evaluatingCli = true;
            try { return new DebuggerEvaluation(this).Check(interpreter.GetHashCode(), frame, expression, imports); }
            finally { evaluatingCli = false; }
        }

        /// <summary>Call from the trusted debug Host's main loop to opt into CLI evaluation.</summary>
        public void ProcessCommands()
        {
            int id = Thread.CurrentThread.ManagedThreadId;
            if (commandThread == 0) Interlocked.CompareExchange(ref commandThread, id, 0);
            if (commandThread != id || evaluatingCli)
                throw new InvalidOperationException("ProcessCommands must run on one main thread without recursion.");
            lock (cliGate)
            {
                if (cliRequests.Count == 0) return;
                evaluatingCli = true;
                try { cliRequests.Dequeue()(); }
                finally { evaluatingCli = false; }
            }
        }

        internal string AttachCli()
        {
            lock (cliGate) return (cli = new DebuggerEvaluation(this)).SessionId;
        }

        internal void DetachCli()
        {
            lock (cliGate)
            {
                cli = null;
                cliRequests.Clear();
            }
        }

        DebuggerEvaluation StopCli(KeyValuePair<int, StackFrameInfo[]>[] frames)
        {
            lock (cliGate)
            {
                if (cli == null) return null;
                cli.SetFrames(frames);
                return cli;
            }
        }

        void ResumeCli()
        {
            lock (cliGate) cli?.SetFrames(null);
        }

        void WaitCli(DebuggerEvaluation session)
        {
            while (cli == session && session.Frames != null)
            {
                if (commandThread == Thread.CurrentThread.ManagedThreadId) ProcessCommands();
                Thread.Sleep(5);
            }
        }

        internal void EnqueueCli(DebugSocket socket, byte[] request)
        {
            lock (cliGate)
            {
                var session = cli ?? throw new InvalidOperationException("CLI handshake required.");
                request = session.Receiver.Read(request);
                if (request == null) return;
                if (!CliEnabled) throw new InvalidOperationException("Host must call DebugService.ProcessCommands().");
                cliRequests.Enqueue(() =>
                {
                    using (var input = new BinaryReader(new MemoryStream(request)))
                    using (var stream = new MemoryStream())
                    using (var output = new BinaryWriter(stream))
                    {
                        output.Write(input.ReadInt32());
                        try
                        {
                            output.Write(true);
                            session.Execute(input, output);
                        }
                        catch (Exception e)
                        {
                            stream.Position = sizeof(int);
                            output.Write(false);
                            output.Write(e.GetBaseException().Message);
                        }
                        CliProtocol.Send(socket, DebugMessageType.SCCliResult, stream);
                    }
                });
            }
        }
    }
}
