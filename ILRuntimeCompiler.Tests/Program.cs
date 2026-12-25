using System.Reflection;
using ILRuntime;
using ILRuntime.Hybrid;
using ILRuntime.Runtime;

var bytes = File.ReadAllBytes(args[1]);
int mode = int.Parse(args[2]);
PrecompiledAssembly Read(byte[] data) => PrecompiledAssembly.FromStream(new BinaryReader(new MemoryStream(data)));
void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

var assembly = Read(bytes);
Check(assembly.Mode == mode && assembly is not AssemblyPatchInfo, "Wrong output mode");
using var stream = new MemoryStream();
assembly.WriteToStream(new BinaryWriter(stream));
Check(stream.ToArray().SequenceEqual(bytes), "Round trip changed the file");
foreach (var invalid in new byte[] { 1, 255 })
{
    var corrupt = (byte[])bytes.Clone();
    corrupt[6] = invalid;
    corrupt[8] = 0;
    try { Read(corrupt); throw new Exception("Invalid mode accepted"); }
    catch (NotSupportedException) { }
}
Check(assembly.Types.SelectMany(t => t.Methods).All(m => m.IsRegisterVM == (mode != 0)), "Mixed VM modes");
if (args.Length == 4 && args[3] == "--roundtrip")
{
    Console.WriteLine($"Mode {mode}: {assembly.Types.Length} types, {assembly.Types.Sum(t => t.Methods.Length)} methods roundtripped");
    return;
}
var child = assembly.Types.Single(t => t.Name == "Child");
Check(bytes[7] == 2, "Expected compact ILRN");
int Section(int index) => BitConverter.ToInt32(bytes, 20 + index * 20);
void Reject(int offset, byte value)
{
    var corrupt = (byte[])bytes.Clone();
    corrupt[offset] = value;
    try { Read(corrupt); throw new Exception("Invalid data accepted at " + offset); }
    catch (InvalidDataException) { }
}
Reject(Section(0), 1); // string pool is still empty
Reject(Section(1) + 4, 1); // no previous type
var invalidOperand = (byte[])bytes.Clone();
int firstOp = Section(7) + (mode == 0 ? 4 : 6);
invalidOperand[firstOp + 1] |= 4;
invalidOperand[firstOp + 2] = 0; // a present operand cannot encode zero
try { Read(invalidOperand); throw new Exception("Noncanonical operand accepted"); }
catch (InvalidDataException) { }

var number = child.Fields.Single(f => f.Name == "Number");
Check(assembly.FieldReferences.Count(f => f.Name == "Number") == 1, "Repeated field");
Check(assembly.TypeReferences.Count(t => t.Name == "Example.Child") == 1, "Repeated type");
Check(ReferenceEquals(assembly.StringReferences.Single(s => s == "Number"), number.Name), "String pool");
Check(ReferenceEquals(child.Methods.Single(m => m.Name == "Sum").ReturnType, number.FieldType), "Signature pool");
object Constant(string name, bool wide)
{
    var method = child.Methods.Single(m => m.Name == name);
    var code = (Array)typeof(MethodPatchInfo).GetProperty(mode == 0 ? "CodeBody" : "CodeBodyRegister",
        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(method);
    var op = code.GetValue(0);
    string field = mode == 0 ? (wide ? "TokenLong" : "TokenInteger") : (wide ? "OperandLong" : "Operand");
    return op.GetType().GetField(field).GetValue(op);
}
Check((long)Constant("Min", true) == long.MinValue && (long)Constant("Max", true) == long.MaxValue,
    "64-bit signed endpoints");
Check((int)Constant("Single", false) == BitConverter.SingleToInt32Bits(-1234.125f), "Single bits");
Check((long)Constant("NegativeZero", true) == BitConverter.DoubleToInt64Bits(-0.0), "Signed zero bits");
var invalidSwitch = (byte[])bytes.Clone();
// Directory entry 5 points at the jump table count, length, then target PCs.
int jumpTables = BitConverter.ToInt32(bytes, 16 + 5 * 20 + 4);
BitConverter.GetBytes(int.MaxValue).CopyTo(invalidSwitch, jumpTables + 8);
try { Read(invalidSwitch); throw new Exception("Invalid switch target accepted"); }
catch (InvalidDataException) { }
Check(child.Interfaces.Single().Name == "Example.IValue", "Missing interface");
Check(assembly.Types.Single(t => t.Name == "Child+Nested`1").Fields.Single().FieldType.IsGenericParameter, "Nested generic");
Check(child.Methods.Single(m => m.Name == "Identity").GenericParameters.Length == 1, "Generic method");
var matrix = child.Methods.Single(m => m.Name == "Matrix");
Check(matrix.Parameters.Single().IsByReference && matrix.Parameters.Single().ElementType.ArrayRank == 2 &&
    matrix.ReturnType.ArrayRank == 2, "By-ref rectangular array signature");
var typeOf = child.Methods.Single(m => m.Name == "TypeOfChild");
if (mode != 0)
{
    var instructions = (Array)typeof(MethodPatchInfo).GetProperty("CodeBodyRegister",
        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(typeOf);
    Check(instructions.Cast<object>().Any(op => op.GetType().GetField("Code").GetValue(op).ToString() == "Call") == (mode == 1),
        "Only Neo may fold Type.GetTypeFromHandle");
}
Check(child.Methods.Single(m => m.Name == "Select").ExceptionHandlers.Length == 1, "Missing catch");
Check(assembly.JumpTables.Single().Length == 4, "Switch");
Check(assembly.MethodReferences.Count(m => m.IsGenericInstance && m.GenericDefinition.Name == "Identity") == 2, "Generic calls");

var domain = new ILRuntime.Runtime.Enviorment.AppDomain(mode switch {
    0 => ILRuntimeJITFlags.NoJIT, 1 => ILRuntimeJITFlags.JITImmediately, 2 => ILRuntimeJITFlags.JITNeo,
    _ => throw new ArgumentOutOfRangeException(nameof(mode))
});
using var input = File.OpenRead(args[0]);
domain.LoadAssembly(input);
if (mode == 2)
{
    var external = assembly.Types.Single(t => t.Name == "ExternalBase");
    var derived = assembly.Types.Single(t => t.Name == "Derived");
    Check(external.RequiresVirtualBinding && derived.RequiresVirtualBinding && !child.RequiresVirtualBinding,
        "Adaptor-dependent binding must follow inheritance");
    Check(external.Layout.PrimitiveBytes >= 4 && external.Layout.VirtualMethods.Length == 0, "External base layout");
    Check(assembly.MethodReferences[external.Methods.Single(m => m.Name == "System.IDisposable.Dispose").Overrides.Single()].Name == "Dispose",
        "Explicit interface implementation");
    Check(assembly.MethodReferences.Any(m => m.Name == "ToString" && m.DeclaringType.Name == "System.Object"),
        "Virtual call must retain its declared target");
    Check(child.Layout.VirtualMethods.Length >= 2 && child.InterfaceOffsets.Single().Name == "Example.IValue", "Dispatch slots");
    Check(child.Layout.ReferenceCount == 1 && child.StaticPrimitiveBytes == 8, "Instance/static layout");
    Check(child.Fields.Single(f => f.Name == "Label").PrimitiveOffset > 0, "Field offset");
}
object Evaluate(string name, params object[] arguments)
{
    // Small independent evaluator for the two straight-line test methods.
    var method = child.Methods.Single(m => m.Name == name);
    var body = (Array)typeof(MethodPatchInfo).GetProperty(mode == 0 ? "CodeBody" : "CodeBodyRegister",
        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(method);
    var stack = new Stack<object>();
    var registers = Enumerable.Range(0, arguments.Length).ToDictionary(i => i, i => arguments[i]);
    foreach (object op in body)
    {
        int Reg(int i) => (short)op.GetType().GetField("Register" + i).GetValue(op);
        string code = op.GetType().GetField("Code").GetValue(op).ToString();
        switch (code)
        {
            case "Ldarg_0": stack.Push(arguments[0]); break;
            case "Ldarg_1": stack.Push(arguments[1]); break;
            case "Move": registers[Reg(1)] = registers[Reg(2)]; break;
            case "Add" when mode == 0: stack.Push((int)stack.Pop() + (int)stack.Pop()); break;
            case "Add": registers[Reg(1)] = (int)registers[Reg(2)] + (int)registers[Reg(3)]; break;
            case "Ret": return mode == 0 ? stack.Pop() : registers[Reg(1)];
            default: throw new Exception(code);
        }
    }
    throw new Exception("Missing return");
}
foreach (var (a,b) in new[] { (3,7), (-4,11), (int.MaxValue,1) })
    Check(Equals(Evaluate("Sum", a, b), domain.Invoke("Example.Child", "Sum", null, a, b)), "Arithmetic differs from runtime");
foreach (object value in new object[] { 42, "hello" })
{
    var types = new[] { domain.GetType(value.GetType()) };
    var expected = domain.InvokeGenericMethod("Example.Child", "Identity", types, null, value);
    Check(Equals(Evaluate("Identity", value), expected), "Generic result differs from runtime");
}
domain.Dispose();
Console.WriteLine($"Mode {mode} passed");
