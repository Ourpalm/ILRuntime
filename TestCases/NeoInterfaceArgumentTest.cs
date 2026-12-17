using System;

namespace TestCases
{
    public static class NeoInterfaceArgumentTest
    {
        interface IFormation
        {
            int Seed(int cell, int value);
            float Position(int cell, bool isSelf);
            int Pack(bool flag, byte index, short offset, char marker);
        }

        sealed class Formation : IFormation
        {
            public int Seed(int cell, int value) => cell + value;
            public float Position(int cell, bool isSelf) => isSelf ? 0f : 10.2f;
            public int Pack(bool flag, byte index, short offset, char marker)
                => (flag ? 1000000 : 0) + index * 10000 + offset * 100 + marker;
        }

        public static void NeoInterfaceBoolArgument()
        {
            IFormation formation = new Formation();
            // The next call reuses the same argument bytes. False must overwrite
            // all four bytes that the implementation tests in its branch.
            int seed = formation.Seed(1, 0x12345600);
            float enemy = formation.Position(1, false);
            float self = formation.Position(1, true);
            if (seed != 0x12345601 || enemy != 10.2f || self != 0f)
                throw new Exception($"enemy={enemy}, self={self}");
        }

        public static void NeoInterfaceNarrowArguments()
        {
            IFormation formation = new Formation();
            int value = formation.Pack(false, 7, -3, 'A');
            if (value != 69765) throw new Exception("Packed arguments: " + value);
        }
    }
}
