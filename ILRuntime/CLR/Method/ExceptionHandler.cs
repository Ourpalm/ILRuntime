using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using ILRuntime.CLR.TypeSystem;

namespace ILRuntime.CLR.Method
{
    enum ExceptionHandlerType
    {
        Catch,
        Finally,
        Fault,
#if ENABLE_NEO_MODE
        Filter,
#endif
    }
    class ExceptionHandler
    {
        public ExceptionHandlerType HandlerType { get; set; }

        public int TryStart { get; set; }
        public int TryEnd { get; set; }
        public int HandlerStart { get; set; }
        public int HandlerEnd { get; set; }
        public IType CatchType { get; set; }
#if ENABLE_NEO_MODE
        public int FilterStart { get; set; }
        public int ExceptionOffset { get; set; }
        public int ExceptionRefOffset { get; set; }
#endif
    }
}
