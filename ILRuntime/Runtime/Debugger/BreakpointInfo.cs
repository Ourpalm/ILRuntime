using ILRuntime.Runtime.Debugger.Protocol;
using ILRuntime.Runtime.Intepreter;
using System;

namespace ILRuntime.Runtime.Debugger
{
    class BreakpointInfo
    {
        public int BreakpointHashCode { get; set; }
        public int MethodHashCode { get; set; }
        public int StartLine { get; set; }
        public bool Enabled { get; set; }
        public BreakpointConditionDetails Condition { get; set; }
        public UsingInfo[] UsingInfos { get; set; }

        public bool CheckCondition(DebugService debugService, ILIntepreter intp, ref StackFrameInfo[] stackFrameInfos, ref string error)
        {
            var condition = Condition;
            if (condition == null) return true;
            try
            {
                if (condition.ExpressionError) throw condition.Exception;
                stackFrameInfos = debugService.GetStackFrameInfo(intp);
                return debugService.CheckCondition(intp, stackFrameInfos[0], condition.Parsed, UsingInfos);
            }
            catch (Exception ex)
            {
                // Preserve the debugger's stop-with-error behavior.
                error = ex.GetBaseException().Message;
                return true;
            }
        }
    }

    public class BreakpointConditionDetails : BreakpointCondition
    {
        internal DebugExpression Parsed;
        public bool ExpressionError { get; set; }
        public Exception Exception { get; set; }
    }
}
