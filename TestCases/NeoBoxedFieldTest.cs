using System;
using ILRuntime.Runtime.CLRBinding;
using ILRuntimeTest.TestFramework;

namespace TestCases
{
    static class NeoBoxedFieldTest
    {
        static void BuildVector(bool first, out UnboundBenchmarkVector result)
        {
            result = default;
            result = first ? new UnboundBenchmarkVector { X = 7 } : new UnboundBenchmarkVector { Y = 9 };
        }

        [SkipCLRBindingGeneration]
        public static void BoxedOutAssignment()
        {
            BuildVector(true, out var value);
            if (value.X != 7 || value.Y != 0)
                throw new InvalidOperationException("Lost boxed out value on the first branch");
            BuildVector(false, out value);
            if (value.X != 0 || value.Y != 9)
                throw new InvalidOperationException("Lost boxed out value on the second branch");
        }

        sealed class Owner
        {
            public object Tag;
            public UnboundBenchmarkVector Vector;
            public UnboundBenchmarkVector Second;
        }

        [SkipCLRBindingGeneration]
        public static void BoxedFieldAliases()
        {
            var owner = new Owner();
            var other = new Owner();
            owner.Vector.X = 10;
            owner.Vector.Y = 20;
            ref float first = ref owner.Vector.X;
            ref float second = ref owner.Second.X;
            ref float third = ref other.Vector.X;
            first++;
            second = 2;
            third = 3;
            if (owner.Vector.X != 11 || owner.Vector.Y != 20 || owner.Second.X != 2 || other.Vector.X != 3)
                throw new InvalidOperationException("Boxed field address lost its owner or offset");
        }

        [SkipCLRBindingGeneration]
        public static void BoxedFieldCopy()
        {
            var owner = new Owner();
            owner.Vector.X = 10;
            owner.Second = owner.Vector;
            owner.Vector.X++;
            if (owner.Vector.X != 11 || owner.Second.X != 10)
                throw new InvalidOperationException("Boxed struct assignment shared mutable storage");
        }

        [SkipCLRBindingGeneration]
        public static void MutateDefaultClrStruct()
        {
            var owner = new Owner { Tag = "untouched" };
            var other = new Owner();
            owner.Vector.X++;
            owner.Vector.X = owner.Vector.X + 2;
            owner.Vector.Y = 4;
            owner.Vector.Normalize();
            if (owner.Vector.X != 0.6f || owner.Vector.Y != 0.8f || owner.Vector.Z != 0 ||
                other.Vector.X != 0 || (string)owner.Tag != "untouched")
                throw new InvalidOperationException("Incorrect boxed CLR struct field writeback");
        }
    }
}
