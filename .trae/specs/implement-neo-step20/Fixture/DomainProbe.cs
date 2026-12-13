using System.Threading.Tasks;

namespace TestCases
{
    public static class DomainProbe
    {
        struct Entry { public int Value; }
        static Entry[] values;

        public static async Task<int> ReadAfter(Task<int> gate, int value)
        {
            values = new Entry[1];
            values[0].Value = value;
            int delta = await gate;
            return values[0].Value + delta;
        }
    }
}
