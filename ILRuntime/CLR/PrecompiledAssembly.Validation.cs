using System;
using ILRuntime.Metadata;
using System.IO;
using ILRuntime.Runtime.Intepreter.OpCodes;
using ILRuntime.Runtime.Intepreter.RegisterVM;

using ILRuntime.Hybrid;

namespace ILRuntime
{
    // Fixed prefix of a type's layout. Platform-dependent fields are laid out
    // in declaration order from the field signatures at binding time.
    internal sealed class PrecompiledTypeLayout
    {
        public int PrimitiveBytes { get; }
        public int ReferenceCount { get; }
        public int[] VirtualMethods { get; }

        public PrecompiledTypeLayout(int primitiveBytes, int referenceCount, int[] virtualMethods)
        {
            if (primitiveBytes < 0 || referenceCount < 0)
#if DEBUG
                throw new InvalidDataException("Negative type layout size");
#else
                throw new InvalidDataException();
#endif
            PrimitiveBytes = primitiveBytes;
            ReferenceCount = referenceCount;
            VirtualMethods = virtualMethods;
        }

        internal void Write(BinaryWriter writer)
        {
            writer.WriteNumber(PrimitiveBytes);
            writer.WriteNumber(ReferenceCount);
            writer.WriteNumber(VirtualMethods.Length);
            foreach (int index in VirtualMethods) writer.WriteNumber(index);
        }

        internal static PrecompiledTypeLayout Read(BinaryReader reader)
        {
            int bytes = reader.ReadNumber(), refs = reader.ReadNumber();
            var methods = new int[PrecompiledAssembly.Count(reader)];
            for (int i = 0; i < methods.Length; i++) methods[i] = reader.ReadNumber();
            return new PrecompiledTypeLayout(bytes, refs, methods);
        }
    }

#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
    internal partial class PrecompiledAssembly
    {
#if DEBUG
        static void Index(long index, int length, string table)
#else
        static void Index(long index, int length)
#endif
        {
            if (index < 0 || index >= length)
#if DEBUG
                throw new InvalidDataException($"Invalid ILRN {table} index {index} (count {length})");
#else
                throw new InvalidDataException();
#endif
        }

        void Validate()
        {
#if ENABLE_NEO_MODE
            if (Bodies != null && JumpTables.Length != 0)
            {
                int maxLength = 0;
                foreach (var type in Types)
                foreach (var method in type.Methods)
                    if (method.RequiresBinding) maxLength = Math.Max(maxLength, method.InstructionCount);
                for (int i = 0; i < JumpTables.Length; i++) ValidateSwitch(i, maxLength);
            }
#endif
            foreach (var type in Types)
            {
                if (HasDefinitionMetadata && type.Layout != null)
                {
                    if (type.RequiresVirtualBinding && (type.Layout.VirtualMethods.Length != 0 || type.InterfaceOffsets.Length != 0))
#if DEBUG
                        throw new InvalidDataException("Deferred type has fixed dispatch slots");
#else
                        throw new InvalidDataException();
#endif
                    if (type.StaticPrimitiveBytes < 0 || type.StaticReferenceCount < 0)
#if DEBUG
                        throw new InvalidDataException("Invalid static field layout");
#else
                        throw new InvalidDataException();
#endif
                    foreach (var field in type.Fields)
                    {
                        int bytes = field.IsStatic ? type.StaticPrimitiveBytes : type.Layout.PrimitiveBytes;
                        int refs = field.IsStatic ? type.StaticReferenceCount : type.Layout.ReferenceCount;
                        if (field.PrimitiveOffset < 0 || field.PrimitiveOffset > bytes ||
                            field.ReferenceOffset < 0 || field.ReferenceOffset > refs)
#if DEBUG
                            throw new InvalidDataException("Invalid field offset for " + field.Name);
#else
                            throw new InvalidDataException();
#endif
                    }
                    foreach (var entry in type.InterfaceOffsets)
                        if (entry.Slot < 0 || entry.Slot > type.Layout.VirtualMethods.Length)
#if DEBUG
                            throw new InvalidDataException("Invalid interface slot for " + entry.Name);
#else
                            throw new InvalidDataException();
#endif
                }
                if (type.Layout != null)
                    foreach (int method in type.Layout.VirtualMethods)
#if DEBUG
                        Index(method, MethodReferences.Length, "vtable");
#else
                        Index(method, MethodReferences.Length);
#endif
                foreach (var m in type.Methods)
                {
                    if (HasDefinitionMetadata)
#if DEBUG
                        foreach (var index in m.Overrides) Index(index, MethodReferences.Length, "override");
#else
                        foreach (var index in m.Overrides) Index(index, MethodReferences.Length);
#endif
                    if (m.IsRegisterVM != (Mode != 0))
#if DEBUG
                        throw new InvalidDataException("Method VM mismatch");
#else
                        throw new InvalidDataException();
#endif
#if ENABLE_NEO_MODE
                    if (UsesMetadataPools && Bodies != null) continue;
                    if (m.Frame != null)
                    {
                        var frame = m.Frame.Value;
                        foreach (var targets in frame.SwitchTargets.Values)
                        foreach (int target in targets)
#if DEBUG
                            Index(target, frame.NeoExecuteBody.Length, "switch target");
#else
                            Index(target, frame.NeoExecuteBody.Length);
#endif
                        continue;
                    }
#endif
                    ValidateBody(m);
                }
            }
        }

        internal void ValidateBody(MethodMetadata m)
        {
            int n = m.IsRegisterVM ? m.CodeBodyRegister.Length : m.CodeBody.Length;
            if (m.IsRegisterVM)
            {
                if (m.RegisterCount < m.Parameters.Length + m.LocalVariables.Length + (m.IsStatic ? 0 : 1) ||
                    m.Relocations.Length != n)
#if DEBUG
                    throw new InvalidDataException("Invalid template frame");
#else
                    throw new InvalidDataException();
#endif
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
#if DEBUG
                        throw new InvalidDataException("Unknown Neo handler");
#else
                        throw new InvalidDataException();
#endif
                    if (filter && (e.FilterStart < e.TryEnd || e.FilterStart >= e.HandlerStart))
#if DEBUG
                        throw new InvalidDataException("Invalid filter interval");
#else
                        throw new InvalidDataException();
#endif
#else
                    if (e.HandlerType > (byte)CLR.Method.ExceptionHandlerType.Fault)
#if DEBUG
                        throw new InvalidDataException("Unknown Legacy handler");
#else
                        throw new InvalidDataException();
#endif
                    bool caught = e.HandlerType == (byte)CLR.Method.ExceptionHandlerType.Catch;
#endif
                    if (caught != (e.CatchTypeIndex != -1) || e.TryStart >= e.TryEnd || e.HandlerStart >= e.HandlerEnd)
#if DEBUG
                        throw new InvalidDataException("Invalid register exception region");
#else
                        throw new InvalidDataException();
#endif
                }
#if DEBUG
                if (e.CatchTypeIndex != -1) Index(e.CatchTypeIndex, TypeReferences.Length, "catch");
                Index(e.TryStart, n, "try start");
                Index(e.HandlerStart, n, "handler start");
#else
                if (e.CatchTypeIndex != -1) Index(e.CatchTypeIndex, TypeReferences.Length);
                Index(e.TryStart, n);
                Index(e.HandlerStart, n);
#endif
                if (e.TryEnd < e.TryStart || e.HandlerEnd < e.HandlerStart ||
                    e.TryEnd > n || e.HandlerEnd > n || (!m.IsRegisterVM && (e.TryEnd == n || e.HandlerEnd == n)))
#if DEBUG
                    throw new InvalidDataException("Invalid ILRN exception region");
#else
                    throw new InvalidDataException();
#endif
#if ENABLE_NEO_MODE
                if (e.HandlerType == (byte)Mono.Cecil.Cil.ExceptionHandlerType.Filter)
#if DEBUG
                    Index(e.FilterStart, n, "filter");
#else
                    Index(e.FilterStart, n);
#endif
#endif
            }
        }

        void ValidateSwitch(int table, int length)
        {
#if DEBUG
            Index(table, JumpTables.Length, "switch");
            foreach (int target in JumpTables[table]) Index(target, length, "switch target");
#else
            Index(table, JumpTables.Length);
            foreach (int target in JumpTables[table]) Index(target, length);
#endif
        }

        void ValidateOp(MethodMetadata method, int pc)
        {
            var op = method.CodeBodyRegister[pc];
            if (!RegisterOpcodes.IsDefined(op.Code))
#if DEBUG
                throw new InvalidDataException("Unknown register opcode");
#else
                throw new InvalidDataException();
#endif
            var entry = method.Relocations[pc];
            int n = method.CodeBodyRegister.Length;
            int id = entry.Index;
            RelocationKind required;
            switch (op.Code)
            {
                case OpCodeREnum.Ldstr:
                    required = RelocationKind.String; break;
                case OpCodeREnum.Switch:
                    required = RelocationKind.Switch; break;
                case OpCodeREnum.EnterCatch:
                    required = RelocationKind.Catch; break;
                case OpCodeREnum.Ldfld:
                case OpCodeREnum.Ldflda:
                case OpCodeREnum.Stfld:
                case OpCodeREnum.Ldsfld:
                case OpCodeREnum.Ldsflda:
                case OpCodeREnum.Stsfld:
                    required = RelocationKind.Field; break;
                case OpCodeREnum.Call:
                case OpCodeREnum.Callvirt:
                case OpCodeREnum.Newobj:
                case OpCodeREnum.Ldftn:
                case OpCodeREnum.Ldvirtftn:
                    required = RelocationKind.Method; break;
                case OpCodeREnum.Initobj when op.Operand2 == 1:
                    required = RelocationKind.Local; break;
                case OpCodeREnum.Ldtoken when entry.Kind == RelocationKind.Field || entry.Kind == RelocationKind.Method:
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
                    required = RelocationKind.Type; break;
                default: required = RelocationKind.Registers; break;
            }
            if (required != entry.Kind || required == RelocationKind.Switch && op.Operand != id ||
                required == RelocationKind.Catch && op.Operand != id)
#if DEBUG
                throw new InvalidDataException($"Invalid {entry.Kind} binding for {op.Code} in {method.Name} at instruction {pc}");
#else
                throw new InvalidDataException();
#endif
            switch (entry.Kind)
            {
                case RelocationKind.Registers: break;
#if DEBUG
                case RelocationKind.Local: Index(id, method.LocalVariables.Length, "local"); break;
#else
                case RelocationKind.Local: Index(id, method.LocalVariables.Length); break;
#endif
                case RelocationKind.Catch:
#if DEBUG
                    Index(id, method.ExceptionHandlers.Length, "handler");
#else
                    Index(id, method.ExceptionHandlers.Length);
#endif
                    var handler = method.ExceptionHandlers[id];
                    if (handler.HandlerStart != pc && handler.FilterStart != pc)
#if DEBUG
                        throw new InvalidDataException("Invalid catch entry");
#else
                        throw new InvalidDataException();
#endif
                    break;
#if DEBUG
                case RelocationKind.Type: Index(id, TypeReferences.Length, "type"); break;
                case RelocationKind.Field: Index(id, FieldReferences.Length, "field"); break;
#else
                case RelocationKind.Type: Index(id, TypeReferences.Length); break;
                case RelocationKind.Field: Index(id, FieldReferences.Length); break;
#endif
                case RelocationKind.Method:
#if DEBUG
                    Index(id, MethodReferences.Length, "method");
#else
                    Index(id, MethodReferences.Length);
#endif
                    if (op.Code == OpCodeREnum.Callvirt && op.Operand4 != 0)
#if DEBUG
                        Index(op.Operand4 - 1, TypeReferences.Length, "constraint");
#else
                        Index(op.Operand4 - 1, TypeReferences.Length);
#endif
                    break;
#if DEBUG
                case RelocationKind.String: Index(id, StringCount, "string"); break;
#else
                case RelocationKind.String: Index(id, StringCount); break;
#endif
                case RelocationKind.Switch: ValidateSwitch(id, n); break;
                default:
#if DEBUG
                    throw new InvalidDataException("Unknown ILRN fixup");
#else
                    throw new InvalidDataException();
#endif
            }
            if (Optimizer.IsBranching(op.Code) || op.Code == OpCodeREnum.Leave || op.Code == OpCodeREnum.Leave_S)
#if DEBUG
                Index(op.Operand, n, "branch");
#else
                Index(op.Operand, n);
#endif
            if (Optimizer.IsIntermediateBranching(op.Code))
#if DEBUG
                Index(op.Operand4, n, "immediate branch");
#else
                Index(op.Operand4, n);
#endif
            if (Optimizer.GetOpcodeDestRegister(ref op, out var dest) && dest != -1)
#if DEBUG
                Index(dest, method.RegisterCount, "result");
#else
                Index(dest, method.RegisterCount);
#endif
            if (Optimizer.GetOpcodeSourceRegister(ref op, method.ReturnType.Name != "System.Void", out var a, out var b, out var c))
            {
#if DEBUG
                if (a != -1) Index(a, method.RegisterCount, "source 1");
                if (b != -1) Index(b, method.RegisterCount, "source 2");
                if (c != -1) Index(c, method.RegisterCount, "source 3");
#else
                if (a != -1) Index(a, method.RegisterCount);
                if (b != -1) Index(b, method.RegisterCount);
                if (c != -1) Index(c, method.RegisterCount);
#endif
            }
        }
        void ValidateOp(OpCode op, int length)
        {
            if (!Enum.IsDefined(typeof(OpCodeEnum), op.Code))
#if DEBUG
                throw new InvalidDataException("Unknown stack opcode");
#else
                throw new InvalidDataException();
#endif
            switch (op.Code)
            {
                case OpCodeEnum.Br: case OpCodeEnum.Br_S: case OpCodeEnum.Leave: case OpCodeEnum.Leave_S:
                case OpCodeEnum.Brtrue: case OpCodeEnum.Brtrue_S: case OpCodeEnum.Brfalse: case OpCodeEnum.Brfalse_S:
                case OpCodeEnum.Beq: case OpCodeEnum.Beq_S: case OpCodeEnum.Bne_Un: case OpCodeEnum.Bne_Un_S:
                case OpCodeEnum.Blt: case OpCodeEnum.Blt_S: case OpCodeEnum.Blt_Un: case OpCodeEnum.Blt_Un_S:
                case OpCodeEnum.Bgt: case OpCodeEnum.Bgt_S: case OpCodeEnum.Bgt_Un: case OpCodeEnum.Bgt_Un_S:
                case OpCodeEnum.Ble: case OpCodeEnum.Ble_S: case OpCodeEnum.Ble_Un: case OpCodeEnum.Ble_Un_S:
                case OpCodeEnum.Bge: case OpCodeEnum.Bge_S: case OpCodeEnum.Bge_Un: case OpCodeEnum.Bge_Un_S:
#if DEBUG
                    Index(op.TokenInteger, length, "branch"); break;
#else
                    Index(op.TokenInteger, length); break;
#endif
                case OpCodeEnum.Call: case OpCodeEnum.Callvirt: case OpCodeEnum.Newobj:
                case OpCodeEnum.Ldftn: case OpCodeEnum.Ldvirtftn:
#if DEBUG
                    if (op.TokenInteger != 0 || HasDefinitionMetadata) Index((long)op.TokenInteger - 1, MethodReferences.Length, "method");
#else
                    if (op.TokenInteger != 0 || HasDefinitionMetadata) Index((long)op.TokenInteger - 1, MethodReferences.Length);
#endif
                    break;
                case OpCodeEnum.Constrained:
#if DEBUG
                    Index(op.TokenLong - 1, MethodReferences.Length, "method");
                    Index(op.TokenInteger, TypeReferences.Length, "type"); break;
#else
                    Index(op.TokenLong - 1, MethodReferences.Length);
                    Index(op.TokenInteger, TypeReferences.Length); break;
#endif
                case OpCodeEnum.Box: case OpCodeEnum.Unbox: case OpCodeEnum.Unbox_Any:
                case OpCodeEnum.Initobj: case OpCodeEnum.Isinst: case OpCodeEnum.Newarr:
                case OpCodeEnum.Stobj: case OpCodeEnum.Ldobj: case OpCodeEnum.Castclass:
#if DEBUG
                    Index(op.TokenInteger, TypeReferences.Length, "type"); break;
#else
                    Index(op.TokenInteger, TypeReferences.Length); break;
#endif
                case OpCodeEnum.Cpobj: case OpCodeEnum.Sizeof: case OpCodeEnum.Ldelem_Any:
                case OpCodeEnum.Stelem_Any: case OpCodeEnum.Ldelema:
#if DEBUG
                    if (HasDefinitionMetadata) Index(op.TokenInteger, TypeReferences.Length, "type");
#else
                    if (HasDefinitionMetadata) Index(op.TokenInteger, TypeReferences.Length);
#endif
                    break;
                case OpCodeEnum.Ldfld: case OpCodeEnum.Stfld: case OpCodeEnum.Ldflda:
                case OpCodeEnum.Ldsfld: case OpCodeEnum.Stsfld: case OpCodeEnum.Ldsflda:
#if DEBUG
                    Index(op.TokenLong, FieldReferences.Length, "field"); break;
                case OpCodeEnum.Ldstr: Index(op.TokenLong, StringCount, "string"); break;
#else
                    Index(op.TokenLong, FieldReferences.Length); break;
                case OpCodeEnum.Ldstr: Index(op.TokenLong, StringCount); break;
#endif
                case OpCodeEnum.Ldtoken:
                    if (HasDefinitionMetadata && op.TokenInteger == 2)
                    {
#if DEBUG
                        Index(op.TokenLong, MethodReferences.Length, "method token");
#else
                        Index(op.TokenLong, MethodReferences.Length);
#endif
                        break;
                    }
                    if (op.TokenInteger != 0 && op.TokenInteger != 1)
#if DEBUG
                        throw new InvalidDataException("Unknown token");
#else
                        throw new InvalidDataException();
#endif
#if DEBUG
                    Index(op.TokenLong, op.TokenInteger == 0 ? FieldReferences.Length : TypeReferences.Length, "token"); break;
#else
                    Index(op.TokenLong, op.TokenInteger == 0 ? FieldReferences.Length : TypeReferences.Length); break;
#endif
                case OpCodeEnum.Switch: ValidateSwitch(op.TokenInteger, length); break;
            }
        }
    }
#endif
}
