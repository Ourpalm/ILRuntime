using System;
using ILRuntime.Mono.Cecil.Cil;

namespace ILRuntime.Runtime.Intepreter.OpCodes
{
    internal static class RegisterOpcodes
    {
#if ILRUNTIME_HARDENED
        internal static bool IsDefined(int value) => OpCodeREnum.IsDefined(value);
#if ILRUNTIME_PRECOMPILED_ONLY
        internal static int FromCecil(Code code) => throw new NotSupportedException("IL compilation disabled");
#else
        internal static int FromCecil(Code code) => OpCodeREnum.FromCecil(code);
#endif
#else
        internal static bool IsDefined(OpCodeREnum value) => Enum.IsDefined(typeof(OpCodeREnum), value);
        internal static OpCodeREnum FromCecil(Code code) => (OpCodeREnum)code;
#endif
    }
}
