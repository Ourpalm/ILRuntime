namespace Game
{
    public static class Team
    {
        public static readonly TeamPlayer[] Players = {
            new TeamPlayer { Name = "Ada", HP = 90 },
            new TeamPlayer { Name = "Bo", HP = 0 },
            new TeamPlayer { Name = "Cy", HP = -5 }
        };
    }

    public class TeamPlayer
    {
        public string Name;
        public int HP;
    }

    public class Broken
    {
        public static Broken[] All = { new Broken(), new Broken(), new Broken() };
        public int Weapon => this == All[1] ? throw new System.Exception("weapon") : 1;
        public int HP => 90;
    }

    public class ColdType
    {
        static ColdType() { Player.Calls++; }
        public static int Value() => 1;
    }

    public class FieldBase
    {
        public object First = "slot zero";
        public System.DateTime Stamp;
    }

    public class FieldFixture : FieldBase
    {
        public static FieldFixture Current = new FieldFixture();
        public static object FirstStatic = "static slot zero";
        public static System.DateTime StaticStamp;
        public static object Adapter;
        public static void Initialize()
        {
            Current.Stamp = new System.DateTime(1234);
            StaticStamp = new System.DateTime(5678);
            Adapter = new System.Func<string, string>(Identity);
        }
        public static string Identity(string s) => s;
    }

    public class Generic<T>
    {
        public static T Echo(T value) => value;
    }

    public class Player
    {
        public static Player Instance = new Player();
        public static int Calls;
        public int HP = 41;
        public int Health => HP;
        public static Player Current => Instance;
        public static string Echo(string s, bool b) => b ? s : null;
        public static void Reset() { Calls = 0; }
        public static int Fail() => throw new System.Exception("intentional failure");
        public static int[] Items = { 10, 20 };
        public static Player Find(int id)
        {
            Calls++;
            return Instance;
        }

        public int Add(int a, int b) => a + b;
        public int GetHP() => HP;
        public static int MainThread() => System.Environment.CurrentManagedThreadId;
        public static int Cold(int value) => value + 1;
        [ILRuntime.Runtime.ILRuntimeJIT(ILRuntime.Runtime.ILRuntimeJITFlags.JITImmediately)]
        public static int Register(int value) => System.Math.Abs(value);
        public static System.Type BoundCall(string name) => System.Type.GetType(name);
        public static string FourArgs(string a, string b, string c, string d) => string.Concat(d, c, b, a);
        public static int BoolCall(bool flag) => System.Convert.ToInt32(flag);
        public static int EnumCall(System.DayOfWeek day) => ReadDay(day);
        static int ReadDay(System.DayOfWeek day)
        {
            try { return (int)day; }
            finally { Calls++; }
        }
        public static int InterfaceCall(System.IComparable other) => other.CompareTo(null);
        public static object[] Lots()
        {
            var result = new object[100];
            for (int i = 0; i < result.Length; i++) result[i] = new Player();
            return result;
        }
        public static int Overloaded(int value) => value;
        public static bool Overloaded(bool value) => value;
        private int secret = 7;
        public static int CountAndFail() { Calls++; throw new System.Exception("once"); }

        public static void Tick()
        {
            Instance.Update();
        }

        public void Update()
        {
            int hp = HP;
            HP = hp + 1;
            HP = hp;
        }
    }
}
