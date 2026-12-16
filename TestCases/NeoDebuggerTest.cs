using System;
using ILRuntimeTest.TestFramework;

namespace TestCases
{
    public class NeoDebuggerTest
    {
        public int Number = 37;
        public string Label = "receiver";

        struct Payload
        {
            public string Text;
            public long Value;
        }

        public static void InspectFrames()
        {
            int number = 53;
            var payload = new Payload { Text = "nested", Value = 12345678901L };
            new NeoDebuggerTest().Inspect(ref number, "argument", payload);
        }

        void Inspect(ref int number, string text, Payload payload)
        {
            long wide = 4294967297L;
            string local = text + "-local";
            NeoDebuggerHost.Inspect(ref wide);
            if (wide != 4294967297L || local != "argument-local" || number != 53 || payload.Text != "nested")
                throw new Exception("Inspection changed the frame");
        }

        public static void InspectException()
        {
            try
            {
                new NeoDebuggerTest().Throw();
            }
            catch (InvalidOperationException error)
            {
                NeoDebuggerHost.CheckException(error);
            }
        }

        void Throw() => throw new InvalidOperationException("debugger test");
    }
}
