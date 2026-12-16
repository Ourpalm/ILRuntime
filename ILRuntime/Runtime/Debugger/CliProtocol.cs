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
        public const int Version = 0x494c4301;
        public enum Op : byte { Eval, Children, Release }
    }

    public partial class DebugService
    {
        [ThreadStatic] static bool evaluatingCli;
        readonly object cliGate = new object();
        readonly Queue<Action> cliRequests = new Queue<Action>();
        volatile int pumpThread;
        volatile DebuggerEvaluation cli;
        internal bool CliEnabled => pumpThread != 0;

        internal bool CheckCondition(ILIntepreter interpreter, StackFrameInfo frame, DebugExpression expression, Protocol.UsingInfo[] imports)
        {
            evaluatingCli = true;
            try { return new DebuggerEvaluation(this).Check(interpreter.GetHashCode(), frame, expression, imports); }
            finally { evaluatingCli = false; }
        }

        /// <summary>Call from the trusted debug Host's main loop to opt into CLI evaluation.</summary>
        public void Pump()
        {
            int id = Thread.CurrentThread.ManagedThreadId;
            if (pumpThread == 0) Interlocked.CompareExchange(ref pumpThread, id, 0);
            if (pumpThread != id || evaluatingCli)
                throw new InvalidOperationException("Pump must run on one main thread without recursion.");
            lock (cliGate)
            {
                if (cliRequests.Count == 0) return;
                evaluatingCli = true;
                try { cliRequests.Dequeue()(); }
                finally { evaluatingCli = false; }
            }
        }

        internal void AttachCli()
        {
            lock (cliGate) cli = new DebuggerEvaluation(this);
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
                if (pumpThread == Thread.CurrentThread.ManagedThreadId) Pump();
                Thread.Sleep(5);
            }
        }

        internal void EnqueueCli(DebugSocket socket, byte[] request)
        {
            lock (cliGate)
            {
                var session = cli ?? throw new InvalidOperationException("CLI handshake required.");
                if (!CliEnabled) throw new InvalidOperationException("Host must call DebugService.Pump().");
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
                            if (stream.Position > 65528) throw new InvalidOperationException("Response too large. Reduce --limit.");
                        }
                        catch (Exception e)
                        {
                            stream.Position = sizeof(int);
                            output.Write(false);
                            output.Write(e.GetBaseException().Message);
                        }
                        socket.Send(DebugMessageType.SCCliResult, stream.GetBuffer(), (int)stream.Position);
                    }
                });
            }
        }
    }
}
