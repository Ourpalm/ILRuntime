#if ENABLE_NEO_MODE
using System;
using System.Text;
using System.Collections.Generic;
using ILRuntime.CLR.Method;
using ILRuntime.Runtime.Intepreter.RegisterVM;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Intepreter;
using ILRuntime.Runtime.Stack;

namespace ILRuntime.Runtime.Debugger
{
    public partial class DebugService
    {
        static bool IsNeoFrame(StackFrame frame) =>
            frame.IsRegister && frame.Method.CompiledFrame.NeoExecuteBody != null;

        static unsafe object ReadNeoVariable(ILIntepreter interpreter, StackFrame frame, int register, out IType type)
        {
            var method = frame.Method;
            ref readonly var layout = ref method.CompiledFrame;
            int local = register - layout.ParamInfos.Length;
            if (register < 0 || register >= layout.LocalInfos.Length)
                throw new ArgumentOutOfRangeException(nameof(register));

            if (local >= method.LocalVariableCount)
                type = layout.LocalTypes[register];
            else if (local >= 0)
                type = interpreter.AppDomain.GetType(method.Variables[local].VariableType,
                    method.DeclearingType, method);
            else if (register == 0 && method.HasThis)
                type = method.DeclearingType;
            else
                type = method.Parameters[register - (method.HasThis ? 1 : 0)];

#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
            // Breakpoints fire before executing the current instruction.
            if (local >= 0 && layout.DebugLocalMoves != null)
            {
                for (int i = layout.DebugLocalMoves.Count - 1; i >= 0; i--)
                {
                    var move = layout.DebugLocalMoves[i];
                    if (move.Local != register || move.Instruction >= frame.Address.Value) continue;
                    register = move.Register;
                    type = layout.LocalTypes[register];
                    break;
                }
            }
#endif
            var slot = layout.LocalInfos[register];
            byte* source = (byte*)frame.BasePointer + slot.Offset;
            var refs = interpreter.Stack.ManagedStack;
            if (slot.IsRef)
            {
                if (type.IsByRef)
                    type = type.ElementType;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                if (*(int*)source == int.MinValue)
                    return null;
#endif
                return interpreter.ReadAddress(*(int*)source, *(int*)(source + 4), type, refs);
            }
            // Byref-like values cannot be boxed, even when formatting exception diagnostics.
            if (type is ILRuntime.CLR.TypeSystem.CLRType view && (view.IsSpanView || view.IsSpanCursor))
                return $"{type.FullName} (start={*(int*)(source + 4)}, length={*(int*)(source + 8)})";
            return interpreter.ReadValue(source, type, refs, frame.ManagedStackBase + slot.RefOffset);
        }

        // The wire address is opaque. Negative handles encode a physical frame and
        // a register in the active frame or one of its inline scopes.
        static object ResolveNeoVariable(ILIntepreter interpreter, long address)
        {
            long key = ~address;
            var frame = interpreter.Stack.Frames.ToArray()[(int)(key >> 32)];
            if (!IsNeoFrame(frame))
                throw new InvalidOperationException("The variable belongs to an incompatible stack frame.");
            int register = unchecked((int)key);
            var symbol = NeoSymbol(frame);
            while (true)
            {
                var method = symbol.Method;
                int start = symbol.ParentSymbol == null ? 0 : symbol.ParentSymbol.BaseRegisterIndex;
                int length = method.ParameterCount + (method.HasThis ? 1 : 0) + method.LocalVariableCount;
                if (register >= start && register < start + length)
                    return ReadNeoVariable(interpreter, frame, register, out _);
                if (symbol.ParentSymbol == null) throw new ArgumentOutOfRangeException(nameof(address));
                symbol = symbol.ParentSymbol.Value;
            }
        }

        static string NeoVariableName(ILMethod method, int register)
        {
            int local = register - method.ParameterCount - (method.HasThis ? 1 : 0);
            if (local >= 0)
            {
                var variable = method.Variables[local];
                method.Definition.DebugInformation.TryGetName(variable, out var name);
                return string.IsNullOrEmpty(name) ? "v" + local : name;
            }
            int index = register - (method.HasThis ? 1 : 0);
            if (index < 0) return "this";
            string parameter = method.Definition.Parameters[index].Name;
            return string.IsNullOrEmpty(parameter) ? "arg" + index : parameter;
        }

        static RegisterVMSymbol NeoSymbol(StackFrame frame)
        {
            var method = frame.Method;
            if (frame.Address != null && method.RegisterVMSymbols != null &&
                method.RegisterVMSymbols.TryGetValue(frame.Address.Value, out var symbol))
                return symbol;
            return new RegisterVMSymbol { Method = method };
        }

        static int NeoStepDepth(ILIntepreter interpreter)
        {
            int depth = interpreter.Stack.Frames.Count;
            foreach (var frame in interpreter.Stack.Frames)
                if (IsNeoFrame(frame))
                    for (var parent = NeoSymbol(frame).ParentSymbol; parent != null; parent = parent.Value.ParentSymbol)
                        depth++;
            return depth;
        }

        IEnumerable<StackFrameInfo> NeoFrames(ILIntepreter interpreter, StackFrame frame, int index)
        {
            var symbol = NeoSymbol(frame);
            while (true)
            {
                yield return NeoFrameInfo(interpreter, frame, index, symbol);
                if (symbol.ParentSymbol == null) yield break;
                symbol = symbol.ParentSymbol.Value;
            }
        }

        StackFrameInfo NeoFrameInfo(ILIntepreter interpreter, StackFrame frame, int index, RegisterVMSymbol symbol)
        {
            var method = symbol.Method;
            var info = CreateStackFrameInfo(method, symbol.Instruction);
            int start = symbol.ParentSymbol == null ? 0 : symbol.ParentSymbol.BaseRegisterIndex;
            info.ArgumentCount = method.ParameterCount + (method.HasThis ? 1 : 0);
            info.LocalVariables = new VariableInfo[info.ArgumentCount + method.LocalVariableCount];
            for (int i = 0; i < info.LocalVariables.Length; i++)
            {
                object value = ReadNeoVariable(interpreter, frame, start + i, out var type);
                var variable = VariableInfo.FromObject(value);
                variable.Address = ~(((long)index << 32) | (uint)(start + i));
                variable.Name = NeoVariableName(method, i);
                variable.TypeName = type.FullName;
                variable.ValueObjType = type.ReflectionType;
                info.LocalVariables[i] = variable;
            }
            return info;
        }

        // Exception capture must not re-enter interpreted code via user ToString overrides.
        static string DiagnosticValue(object value)
        {
            if (value == null) return "null";
            // Delegate adapters inherit ILTypeInstance but have no interpreted Type.
            if (value is DelegateAdapter adapter) return adapter.GetType().FullName;
            if (value is ILTypeInstance instance) return instance.Type.FullName;
            var type = value.GetType();
            return type.IsPrimitive || type.IsEnum || value is string || value is decimal
                ? value.ToString() : type.FullName;
        }

        static string NeoLocalInfo(ILIntepreter interpreter, StackFrame frame)
        {
            var text = new StringBuilder();
            int start = frame.Method.CompiledFrame.ParamInfos.Length;
            for (int i = 0; i < frame.Method.LocalVariableCount; i++)
            {
                object value = ReadNeoVariable(interpreter, frame, start + i, out var type);
                text.AppendFormat("{0} {1} = {2}", type.Name, NeoVariableName(frame.Method, start + i), DiagnosticValue(value)).AppendLine();
            }
            return text.ToString();
        }

        static string NeoThisInfo(ILIntepreter interpreter, StackFrame frame)
        {
            if (!frame.Method.HasThis) return "null";
            object receiver = ReadNeoVariable(interpreter, frame, 0, out _);
            if (receiver is CrossBindingAdaptorType adaptor)
                receiver = adaptor.ILInstance;
            if (receiver == null) return "null";
            if (frame.Method.DeclearingType.IsEnum) return DiagnosticValue(receiver);
            var instance = (ILTypeInstance)receiver;
            var text = new StringBuilder();
            for (int index = 0; index < instance.Type.TotalFieldCount; index++)
            {
                instance.Type.GetField(index, out Mono.Cecil.FieldDefinition field);
                text.AppendFormat("{0} {1} = {2}", field.FieldType.Name, field.Name, DiagnosticValue(instance[index])).AppendLine();
            }
            return text.ToString();
        }

        static unsafe StringBuilder DumpNeoStack(RuntimeStack stack)
        {
            var text = new StringBuilder();
            foreach (var frame in stack.Frames.ToArray())
            {
                text.AppendLine(frame.Method.ToString());
                if (!IsNeoFrame(frame)) continue;
                ref readonly var layout = ref frame.Method.CompiledFrame;
                for (int i = 0; i < layout.LocalInfos.Length; i++)
                {
                    var slot = layout.LocalInfos[i];
                    text.AppendFormat("r{0} +{1} refs[{2}..{3}) ", i, slot.Offset,
                        frame.ManagedStackBase + slot.RefOffset, frame.ManagedStackBase + slot.RefOffset + slot.RefCount);
                    var bytes = (byte*)frame.BasePointer + slot.Offset;
                    for (int j = 0; j < slot.Size; j++)
                        text.Append(bytes[j].ToString("X2"));
                    text.AppendLine();
                }
            }
            return text;
        }
    }
}
#endif
