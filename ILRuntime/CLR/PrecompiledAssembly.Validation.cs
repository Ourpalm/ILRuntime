using System;
using System.IO;
using ILRuntime.Runtime.Intepreter.OpCodes;
using ILRuntime.Runtime.Intepreter.RegisterVM;

using ILRuntime.Hybrid;

namespace ILRuntime
{
    // Fixed prefix of a type's layout. Platform-dependent fields are laid out
    // in declaration order from the field signatures at binding time.
    public sealed class PrecompiledTypeLayout
    {
        public int PrimitiveBytes { get; }
        public int ReferenceCount { get; }
        public int[] VirtualMethods { get; }

        public PrecompiledTypeLayout(int primitiveBytes, int referenceCount, int[] virtualMethods)
        {
            if (primitiveBytes < 0 || referenceCount < 0)
                throw new InvalidDataException("Negative type layout size");
            PrimitiveBytes = primitiveBytes;
            ReferenceCount = referenceCount;
            VirtualMethods = virtualMethods;
        }

        internal void Write(BinaryWriter writer)
        {
            writer.Write(PrimitiveBytes);
            writer.Write(ReferenceCount);
            writer.Write(VirtualMethods.Length);
            foreach (int index in VirtualMethods) writer.Write(index);
        }

        internal static PrecompiledTypeLayout Read(BinaryReader reader)
        {
            int bytes = reader.ReadInt32(), refs = reader.ReadInt32();
            var methods = new int[PrecompiledAssembly.Count(reader)];
            for (int i = 0; i < methods.Length; i++) methods[i] = reader.ReadInt32();
            return new PrecompiledTypeLayout(bytes, refs, methods);
        }
    }

    public partial class PrecompiledAssembly
    {
        static void Index(long index, int length, string table)
        {
            if (index < 0 || index >= length)
                throw new InvalidDataException($"Invalid ILRN {table} index {index} (count {length})");
        }

        void Validate()
        {
            foreach (var type in Types)
            {
                if (HasDefinitionMetadata && type.Layout != null)
                {
                    if (type.RequiresVirtualBinding && (type.Layout.VirtualMethods.Length != 0 || type.InterfaceOffsets.Length != 0))
                        throw new InvalidDataException("Deferred type has fixed dispatch slots");
                    if (type.StaticPrimitiveBytes < 0 || type.StaticReferenceCount < 0)
                        throw new InvalidDataException("Invalid static field layout");
                    foreach (var field in type.Fields)
                    {
                        int bytes = field.IsStatic ? type.StaticPrimitiveBytes : type.Layout.PrimitiveBytes;
                        int refs = field.IsStatic ? type.StaticReferenceCount : type.Layout.ReferenceCount;
                        if (field.PrimitiveOffset < 0 || field.PrimitiveOffset > bytes ||
                            field.ReferenceOffset < 0 || field.ReferenceOffset > refs)
                            throw new InvalidDataException("Invalid field offset for " + field.Name);
                    }
                    foreach (var entry in type.InterfaceOffsets)
                        if (entry.Slot < 0 || entry.Slot > type.Layout.VirtualMethods.Length)
                            throw new InvalidDataException("Invalid interface slot for " + entry.Name);
                }
                if (type.Layout != null)
                    foreach (int method in type.Layout.VirtualMethods)
                        Index(method, MethodReferences.Length, "vtable");
                foreach (var m in type.Methods)
                {
                    if (HasDefinitionMetadata)
                        foreach (var index in m.Overrides) Index(index, MethodReferences.Length, "override");
                    if (m.IsRegisterVM != (Mode != 0)) throw new InvalidDataException("Method VM mismatch");
                    int n = m.IsRegisterVM ? m.CodeBodyRegister.Length : m.CodeBody.Length;
                    if (m.IsRegisterVM)
                    {
                        if (m.RegisterCount < m.Parameters.Length + m.LocalVariables.Length + (m.IsStatic ? 0 : 1) ||
                            m.Relocations.Length != n) throw new InvalidDataException("Invalid template frame");
                        for (int i = 0; i < n; i++) ValidateOp(m, i);
                    }
                    else foreach (var op in m.CodeBody) ValidateOp(op, n);
                    foreach (var e in m.ExceptionHandlers)
                    {
                        if (m.IsRegisterVM)
                        {
#if ENABLE_NEO_MODE
                            var kind = (Mono.Cecil.Cil.ExceptionHandlerType)e.HandlerType;
                            bool caught = kind == Mono.Cecil.Cil.ExceptionHandlerType.Catch;
                            bool filter = kind == Mono.Cecil.Cil.ExceptionHandlerType.Filter;
                            if (!caught && !filter && kind != Mono.Cecil.Cil.ExceptionHandlerType.Finally &&
                                kind != Mono.Cecil.Cil.ExceptionHandlerType.Fault)
                                throw new InvalidDataException("Unknown Neo handler");
                            if (filter && (e.FilterStart < e.TryEnd || e.FilterStart >= e.HandlerStart))
                                throw new InvalidDataException("Invalid filter interval");
#else
                            if (e.HandlerType > (byte)CLR.Method.ExceptionHandlerType.Fault)
                                throw new InvalidDataException("Unknown Legacy handler");
                            bool caught = e.HandlerType == (byte)CLR.Method.ExceptionHandlerType.Catch;
#endif
                            if (caught != (e.CatchTypeIndex != -1) || e.TryStart >= e.TryEnd || e.HandlerStart >= e.HandlerEnd)
                                throw new InvalidDataException("Invalid register exception region");
                        }
                        if (e.CatchTypeIndex != -1) Index(e.CatchTypeIndex, TypeReferences.Length, "catch");
                        Index(e.TryStart, n, "try start");
                        Index(e.HandlerStart, n, "handler start");
                        if (e.TryEnd < e.TryStart || e.HandlerEnd < e.HandlerStart ||
                            e.TryEnd > n || e.HandlerEnd > n || (!m.IsRegisterVM && (e.TryEnd == n || e.HandlerEnd == n)))
                            throw new InvalidDataException("Invalid ILRN exception region");
#if ENABLE_NEO_MODE
                        if (e.HandlerType == (byte)Mono.Cecil.Cil.ExceptionHandlerType.Filter)
                            Index(e.FilterStart, n, "filter");
#endif
                    }
                }
            }
        }

        void ValidateSwitch(int table, int length)
        {
            Index(table, JumpTables.Length, "switch");
            foreach (int target in JumpTables[table]) Index(target, length, "switch target");
        }

        void ValidateOp(MethodPatchInfo method, int pc)
        {
            var op = method.CodeBodyRegister[pc];
            if (!RegisterOpcodes.IsDefined(op.Code)) throw new InvalidDataException("Unknown register opcode");
            var entry = method.Relocations[pc];
            int n = method.CodeBodyRegister.Length;
            int id = entry.Index;
            NeoRelocation required;
            switch (op.Code)
            {
                case OpCodeREnum.Ldstr:
                    required = NeoRelocation.String; break;
                case OpCodeREnum.Switch:
                    required = NeoRelocation.Switch; break;
                case OpCodeREnum.EnterCatch:
                    required = NeoRelocation.Catch; break;
                case OpCodeREnum.Ldfld:
                case OpCodeREnum.Ldflda:
                case OpCodeREnum.Stfld:
                case OpCodeREnum.Ldsfld:
                case OpCodeREnum.Ldsflda:
                case OpCodeREnum.Stsfld:
                    required = NeoRelocation.Field; break;
                case OpCodeREnum.Call:
                case OpCodeREnum.Callvirt:
                case OpCodeREnum.Newobj:
                case OpCodeREnum.Ldftn:
                case OpCodeREnum.Ldvirtftn:
                    required = NeoRelocation.Method; break;
                case OpCodeREnum.Initobj when op.Operand2 == 1:
                    required = NeoRelocation.Local; break;
                case OpCodeREnum.Ldtoken when entry.Kind == NeoRelocation.Field || entry.Kind == NeoRelocation.Method:
                    required = entry.Kind; break;
                case OpCodeREnum.Ldtoken:
                case OpCodeREnum.Sizeof:
                case OpCodeREnum.Initobj:
                case OpCodeREnum.Box:
                case OpCodeREnum.Unbox:
                case OpCodeREnum.Unbox_Any:
                case OpCodeREnum.Isinst:
                case OpCodeREnum.Castclass:
                case OpCodeREnum.Newarr:
                case OpCodeREnum.Ldobj:
                case OpCodeREnum.Stobj:
                case OpCodeREnum.Cpobj:
                case OpCodeREnum.Stelem_Any:
                case OpCodeREnum.Ldelem_Any:
                case OpCodeREnum.Ldelema:
                    required = NeoRelocation.Type; break;
                default: required = NeoRelocation.Registers; break;
            }
            if (required != entry.Kind || required == NeoRelocation.Switch && op.Operand != id ||
                required == NeoRelocation.Catch && op.Operand != id)
                throw new InvalidDataException($"Invalid binding for {op.Code} at instruction {pc}");
            switch (entry.Kind)
            {
                case NeoRelocation.Registers: break;
                case NeoRelocation.Local: Index(id, method.LocalVariables.Length, "local"); break;
                case NeoRelocation.Catch:
                    Index(id, method.ExceptionHandlers.Length, "handler");
                    var handler = method.ExceptionHandlers[id];
                    if (handler.HandlerStart != pc && handler.FilterStart != pc)
                        throw new InvalidDataException("Invalid catch entry");
                    break;
                case NeoRelocation.Type: Index(id, TypeReferences.Length, "type"); break;
                case NeoRelocation.Field: Index(id, FieldReferences.Length, "field"); break;
                case NeoRelocation.Method:
                    Index(id, MethodReferences.Length, "method");
                    if (op.Code == OpCodeREnum.Callvirt && op.Operand4 != 0)
                        Index(op.Operand4 - 1, TypeReferences.Length, "constraint");
                    break;
                case NeoRelocation.String: Index(id, StringCount, "string"); break;
                case NeoRelocation.Switch: ValidateSwitch(id, n); break;
                default: throw new InvalidDataException("Unknown ILRN fixup");
            }
            if (Optimizer.IsBranching(op.Code) || op.Code == OpCodeREnum.Leave || op.Code == OpCodeREnum.Leave_S)
                Index(op.Operand, n, "branch");
            if (op.Code == OpCodeREnum.Sizeof) op.Code = OpCodeREnum.Ldc_I4;
            if (Optimizer.GetOpcodeDestRegister(ref op, out var dest) && dest != -1)
                Index(dest, method.RegisterCount, "result");
            if (Optimizer.GetOpcodeSourceRegister(ref op, method.ReturnType.Name != "System.Void", out var a, out var b, out var c))
            {
                if (a != -1) Index(a, method.RegisterCount, "source 1");
                if (b != -1) Index(b, method.RegisterCount, "source 2");
                if (c != -1) Index(c, method.RegisterCount, "source 3");
            }
        }
        void ValidateOp(OpCode op, int length)
        {
            if (!Enum.IsDefined(typeof(OpCodeEnum), op.Code)) throw new InvalidDataException("Unknown stack opcode");
            switch (op.Code)
            {
                case OpCodeEnum.Br: case OpCodeEnum.Br_S: case OpCodeEnum.Leave: case OpCodeEnum.Leave_S:
                case OpCodeEnum.Brtrue: case OpCodeEnum.Brtrue_S: case OpCodeEnum.Brfalse: case OpCodeEnum.Brfalse_S:
                case OpCodeEnum.Beq: case OpCodeEnum.Beq_S: case OpCodeEnum.Bne_Un: case OpCodeEnum.Bne_Un_S:
                case OpCodeEnum.Blt: case OpCodeEnum.Blt_S: case OpCodeEnum.Blt_Un: case OpCodeEnum.Blt_Un_S:
                case OpCodeEnum.Bgt: case OpCodeEnum.Bgt_S: case OpCodeEnum.Bgt_Un: case OpCodeEnum.Bgt_Un_S:
                case OpCodeEnum.Ble: case OpCodeEnum.Ble_S: case OpCodeEnum.Ble_Un: case OpCodeEnum.Ble_Un_S:
                case OpCodeEnum.Bge: case OpCodeEnum.Bge_S: case OpCodeEnum.Bge_Un: case OpCodeEnum.Bge_Un_S:
                    Index(op.TokenInteger, length, "branch"); break;
                case OpCodeEnum.Call: case OpCodeEnum.Callvirt: case OpCodeEnum.Newobj:
                case OpCodeEnum.Ldftn: case OpCodeEnum.Ldvirtftn:
                    if (op.TokenInteger != 0 || HasDefinitionMetadata) Index((long)op.TokenInteger - 1, MethodReferences.Length, "method");
                    break;
                case OpCodeEnum.Constrained:
                    Index(op.TokenLong - 1, MethodReferences.Length, "method");
                    Index(op.TokenInteger, TypeReferences.Length, "type"); break;
                case OpCodeEnum.Box: case OpCodeEnum.Unbox: case OpCodeEnum.Unbox_Any:
                case OpCodeEnum.Initobj: case OpCodeEnum.Isinst: case OpCodeEnum.Newarr:
                case OpCodeEnum.Stobj: case OpCodeEnum.Ldobj: case OpCodeEnum.Castclass:
                    Index(op.TokenInteger, TypeReferences.Length, "type"); break;
                case OpCodeEnum.Cpobj: case OpCodeEnum.Sizeof: case OpCodeEnum.Ldelem_Any:
                case OpCodeEnum.Stelem_Any: case OpCodeEnum.Ldelema:
                    if (HasDefinitionMetadata) Index(op.TokenInteger, TypeReferences.Length, "type");
                    break;
                case OpCodeEnum.Ldfld: case OpCodeEnum.Stfld: case OpCodeEnum.Ldflda:
                case OpCodeEnum.Ldsfld: case OpCodeEnum.Stsfld: case OpCodeEnum.Ldsflda:
                    Index(op.TokenLong, FieldReferences.Length, "field"); break;
                case OpCodeEnum.Ldstr: Index(op.TokenLong, StringCount, "string"); break;
                case OpCodeEnum.Ldtoken:
                    if (HasDefinitionMetadata && op.TokenInteger == 2)
                    {
                        Index(op.TokenLong, MethodReferences.Length, "method token");
                        break;
                    }
                    if (op.TokenInteger != 0 && op.TokenInteger != 1) throw new InvalidDataException("Unknown token");
                    Index(op.TokenLong, op.TokenInteger == 0 ? FieldReferences.Length : TypeReferences.Length, "token"); break;
                case OpCodeEnum.Switch: ValidateSwitch(op.TokenInteger, length); break;
            }
        }
    }
}
