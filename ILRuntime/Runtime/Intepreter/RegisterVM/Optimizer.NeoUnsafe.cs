#if ENABLE_NEO_MODE
using System;
using ILRuntime.Runtime.Intepreter.OpCodes;

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
    partial class Optimizer
    {
        // Lower raw memory operations separately. Managed addresses retain the
        // two-word reference slot and never enter the native load/store path.
        static bool LowerNativeAccess(ref OpCodeR op, ref CompiledFrame frame, Enviorment.AppDomain domain)
        {
            var code = op.Code;
            bool fieldLoad = code == OpCodeREnum.Ldfld_I1 || code == OpCodeREnum.Ldfld_I2 ||
                code == OpCodeREnum.Ldfld_I4 || code == OpCodeREnum.Ldfld_I8 ||
                code == OpCodeREnum.Ldfld_U1 || code == OpCodeREnum.Ldfld_U2 ||
                code == OpCodeREnum.Ldfld_U4 || code == OpCodeREnum.Ldfld_U8 ||
                code == OpCodeREnum.Ldfld_R4 || code == OpCodeREnum.Ldfld_R8 ||
                code == OpCodeREnum.Ldfld_Ref || code == OpCodeREnum.Ldfld_Value || code == OpCodeREnum.Ldflda;
            bool fieldStore = code == OpCodeREnum.Stfld_I1 || code == OpCodeREnum.Stfld_I2 ||
                code == OpCodeREnum.Stfld_I4 || code == OpCodeREnum.Stfld_I8 ||
                code == OpCodeREnum.Stfld_U1 || code == OpCodeREnum.Stfld_U2 ||
                code == OpCodeREnum.Stfld_U4 || code == OpCodeREnum.Stfld_U8 ||
                code == OpCodeREnum.Stfld_R4 || code == OpCodeREnum.Stfld_R8 ||
                code == OpCodeREnum.Stfld_Ref || code == OpCodeREnum.Stfld_Value;
            bool load = fieldLoad || code == OpCodeREnum.Ldobj || code == OpCodeREnum.Ldind_I ||
                code == OpCodeREnum.Ldind_I1 || code == OpCodeREnum.Ldind_I2 ||
                code == OpCodeREnum.Ldind_I4 || code == OpCodeREnum.Ldind_I8 ||
                code == OpCodeREnum.Ldind_U1 || code == OpCodeREnum.Ldind_U2 || code == OpCodeREnum.Ldind_U4 ||
                code == OpCodeREnum.Ldind_R4 || code == OpCodeREnum.Ldind_R8;
            if (!load && !fieldStore && code != OpCodeREnum.Stind_I1 && code != OpCodeREnum.Stind_I2 &&
                code != OpCodeREnum.Stind_I4 && code != OpCodeREnum.Stind_I8 && code != OpCodeREnum.Stind_R4 &&
                code != OpCodeREnum.Stind_R8 && code != OpCodeREnum.Stind_I &&
                code != OpCodeREnum.Stobj && code != OpCodeREnum.Initobj)
                return false;

            int address = load ? op.Register2 : op.Register1;
            var type = frame.LocalTypes[address];
            if (domain.OfflineFrame != null && (type == domain.LongType || type == domain.ULongType ||
                (type == domain.IntPtrType || type == domain.UIntPtrType) &&
                (code == OpCodeREnum.Ldind_I || code == OpCodeREnum.Stind_I)))
                domain.OfflineFrame.UsesNativeWidth = true;
            if (type != domain.IntPtrType && type != domain.UIntPtrType &&
                (IntPtr.Size != 8 || type != domain.LongType && type != domain.ULongType))
                return false;
            if (code == OpCodeREnum.Initobj && op.Operand2 == 1) return false;

            bool field = fieldLoad || fieldStore;
            int size;
            switch (code)
            {
                case OpCodeREnum.Ldflda: size = 0; break;
                case OpCodeREnum.Ldfld_I1: case OpCodeREnum.Ldind_I1: size = -1; break;
                case OpCodeREnum.Ldfld_I2: case OpCodeREnum.Ldind_I2: size = -2; break;
                case OpCodeREnum.Ldfld_U1: case OpCodeREnum.Ldind_U1:
                case OpCodeREnum.Stfld_I1: case OpCodeREnum.Stfld_U1: case OpCodeREnum.Stind_I1: size = 1; break;
                case OpCodeREnum.Ldfld_U2: case OpCodeREnum.Ldind_U2:
                case OpCodeREnum.Stfld_I2: case OpCodeREnum.Stfld_U2: case OpCodeREnum.Stind_I2: size = 2; break;
                // Negative widths sign-extend the raw load into its VM slot.
                case OpCodeREnum.Ldind_I: size = IntPtr.Size == 4 ? -4 : 8; break;
                case OpCodeREnum.Stind_I: size = IntPtr.Size; break;
                case OpCodeREnum.Ldind_I8: case OpCodeREnum.Ldind_R8: case OpCodeREnum.Ldfld_I8:
                case OpCodeREnum.Ldfld_U8: case OpCodeREnum.Ldfld_R8: case OpCodeREnum.Stind_I8:
                case OpCodeREnum.Stind_R8: case OpCodeREnum.Stfld_I8: case OpCodeREnum.Stfld_U8:
                case OpCodeREnum.Stfld_R8: size = 8; break;
                case OpCodeREnum.Ldind_I4: case OpCodeREnum.Ldind_U4: case OpCodeREnum.Ldind_R4:
                case OpCodeREnum.Ldfld_I4: case OpCodeREnum.Ldfld_U4: case OpCodeREnum.Ldfld_R4:
                case OpCodeREnum.Stind_I4: case OpCodeREnum.Stind_R4: case OpCodeREnum.Stfld_I4:
                case OpCodeREnum.Stfld_U4: case OpCodeREnum.Stfld_R4: size = 4; break;
                case OpCodeREnum.Stobj: case OpCodeREnum.Ldobj: case OpCodeREnum.Initobj:
                case OpCodeREnum.Ldfld_Value:
                    var layout = domain.GetType(op.Operand).NeoValueLayout;
                    if (layout.ReferenceCount != 0) throw new NotSupportedException(layout.Type.FullName);
                    size = layout.Size;
                    break;
                case OpCodeREnum.Stfld_Value:
                    if ((op.Operand3 >> 16) != 0) throw new NotSupportedException("Native store with managed references.");
                    size = op.Operand;
                    break;
                default: throw new NotSupportedException(code.ToString());
            }

            op.Code = code == OpCodeREnum.Ldflda ? OpCodeREnum.NativeFieldAddress :
                code == OpCodeREnum.Initobj ? OpCodeREnum.NativeClear :
                load ? OpCodeREnum.NativeLoad : OpCodeREnum.NativeStore;
            op.Operand = size;
            if (!field) op.Operand2 = 0;
            op.Operand3 = code == OpCodeREnum.Ldobj || code == OpCodeREnum.Ldfld_Value ? 1 : 0;
            op.DstOffset = checked((ushort)frame.LocalInfos[op.Register1].Offset);
            if (code != OpCodeREnum.Initobj)
                op.SrcOffset = checked((ushort)frame.LocalInfos[op.Register2].Offset);
            return true;
        }
    }
}
#endif
