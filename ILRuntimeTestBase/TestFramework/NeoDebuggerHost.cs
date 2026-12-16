using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ILRuntime.Runtime.Debugger;
using ILRuntime.Runtime.Intepreter;
using ILRuntimeTest.TestBase;

namespace ILRuntimeTest.TestFramework
{
    public static class NeoDebuggerHost
    {
        public static void CheckException(Exception error)
        {
#if ENABLE_NEO_MODE && DEBUG && !DISABLE_ILRUNTIME_DEBUG
            if (!((string)error.Data["ThisInfo"]).Contains("Number = 37") ||
                !error.Data.Contains("LocalInfo") || !((string)error.Data["StackTrace"]).Contains("Throw"))
                throw new Exception("Missing throwing frame", error);
#endif
        }

        public static void Inspect(ref long wide)
        {
#if ENABLE_NEO_MODE && DEBUG && !DISABLE_ILRUNTIME_DEBUG
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var domain = TestSession.LastSession.Appdomain;
            var service = domain.DebugService;
            var interpreters = (Dictionary<int, ILIntepreter>)domain.GetType()
                .GetProperty("Intepreters", flags).GetValue(domain);
            var frames = typeof(DebugService).GetMethod("GetStackFrameInfo", flags);
            var active = interpreters.Values.ToArray().Select(i => new
            {
                Interpreter = i,
                Frames = (StackFrameInfo[])frames.Invoke(service, new object[] { i })
            }).Single(x => x.Frames.Length > 0 && x.Frames[0].MethodName.Contains("NeoDebuggerTest"));
            var interpreter = active.Interpreter;
            var top = active.Frames[0];
            var variables = top.LocalVariables;
            if (top.ArgumentCount != 4 || variables[1].Value != "53" || variables[2].Value != "argument" ||
                !variables.Any(v => v.Value == "4294967297") || !variables.Any(v => v.Value == "argument-local") ||
                !active.Frames[1].LocalVariables.Any(v => v.Value == "53") ||
                !service.GetStackTrace(interpreter).Contains("InspectFrames") ||
                !service.GetThisInfo(interpreter).Contains("Label = receiver") ||
                !service.GetLocalVariableInfo(interpreter).Contains("4294967297"))
                throw new Exception("Incorrect Neo frame: " + string.Join(", ", variables.Select(v => v.Name + "=" + v.Value)));
            VariableInfo[] Expand(VariableInfo variable)
            {
                var reference = new VariableReference { Address = variable.Address, Name = variable.Name };
                return (VariableInfo[])typeof(DebugService).GetMethod("EnumChildren", flags)
                    .Invoke(service, new object[] { interpreter.GetHashCode(), 0, reference });
            }
            if (!Expand(variables[0]).Any(v => v.Name == "Number" && v.Value == "37"))
                throw new Exception("Cannot expand Neo receiver");
            var fields = Expand(variables[3]);
            if (!fields.Any(v => v.Name == "Text" && v.Value == "nested") ||
                !fields.Any(v => v.Name == "Value" && v.Value == "12345678901"))
                throw new Exception("Cannot expand Neo struct argument");
#endif
        }
    }
}
